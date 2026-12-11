//! Nkuplay 给各平台原生界面的接口，经 UniFFI 生成 C#（Windows）、Kotlin（Android）、
//! Swift（iOS）的绑定。
//!
//! 界面创建一个 [`Engine`]，给它一个 [`Listener`]：引擎在自己的线程上运行，状态变了、
//! 播放器的状态变了、要平台做什么事时回调 `Listener`（都在引擎线程上，界面自己转回 UI 线程）。
//! 界面要做什么就 [`Engine::send`] 一条 [`Command`]，不等它执行。
//!
//! 画面单独走：界面先 [`start_player`]，再把显示视频的表面交给 [`attach_swap_chain_panel`]
//! （或 [`attach_window`]），每次屏幕刷新调用 [`frame`]。

#[cfg(target_os = "android")]
mod android;

use nkuplay_core::runtime::{self, Runtime};
use nkuplay_core::{Dirs, NkuplayEngine};
use nkuplay_protocol::{Command, CommandError, Effect, MediaSource, Playback, State};
use std::path::PathBuf;
use std::sync::{Arc, Mutex};

uniffi::setup_scaffolding!();

/// 界面这边收引擎消息的一方。都在引擎线程上调用：要更新界面的转到 UI 线程去做，别在这里等。
#[uniffi::export(with_foreign)]
pub trait Listener: Send + Sync {
    /// 状态变了。创建引擎后先交一次。
    fn state(&self, state: State);
    /// 播放器的状态变了，最多每 100 毫秒一次。两次之间按 `phase` 和倍速自己往前推进度条。
    fn playback(&self, playback: Playback);
    /// 要平台替引擎做的事。
    fn effect(&self, effect: Effect);
    /// 一条命令没能执行。
    fn failed(&self, command: Command, error: CommandError);
}

/// 平台存 Bangumi 令牌的地方（安卓：Android Keystore 加密后存）。引擎存取的是一段文字。
/// 在引擎线程上调用。
#[uniffi::export(with_foreign)]
pub trait TokenVault: Send + Sync {
    /// 存着的那段文字；没有时为空。
    fn load(&self) -> Option<String>;
    fn save(&self, text: String);
    fn clear(&self);
}

/// 把界面的 [`TokenVault`] 交给引擎用。
struct Vault(Arc<dyn TokenVault>);

impl nkuplay_core::TokenStore for Vault {
    fn load(&self) -> Option<String> {
        self.0.load()
    }

    fn save(&self, text: String) {
        self.0.save(text);
    }

    fn clear(&self) {
        self.0.clear();
    }
}

/// 把运行时的回调转给界面的 [`Listener`]。
struct Relay(Arc<dyn Listener>);

impl runtime::Listener for Relay {
    fn state(&self, state: &State) {
        self.0.state(state.clone());
    }

    fn playback(&self, playback: &Playback) {
        self.0.playback(playback.clone());
    }

    fn effect(&self, effect: Effect) {
        self.0.effect(effect);
    }

    fn failed(&self, command: &Command, error: &CommandError) {
        self.0.failed(command.clone(), error.clone());
    }
}

/// 调用本身就不对，跟命令执行失败（[`Listener::failed`]）不是一回事。
/// 字段不叫 `message`：Kotlin 的异常自带 `message`，同名会编不过。
#[derive(Debug, uniffi::Error)]
pub enum FfiError {
    /// JSON 写的不是一条命令。
    BadCommand { reason: String },
    /// 播放内核没能启动，例如找不到 libmpv。
    PlayerUnavailable { reason: String },
}

impl std::fmt::Display for FfiError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Self::BadCommand { reason } => write!(f, "not a command: {reason}"),
            Self::PlayerUnavailable { reason } => write!(f, "no player: {reason}"),
        }
    }
}

impl std::error::Error for FfiError {}

/// 在自己线程上运行着的引擎。
#[derive(uniffi::Object)]
pub struct Engine {
    runtime: Mutex<Option<Runtime>>,
}

#[uniffi::export]
impl Engine {
    /// 创建引擎并开始运行。`cache_dir` 放删了能重新取的东西（弹幕、剧照……），
    /// `data_dir` 放媒体库、观看进度和设置；为空时对应的东西不存。
    /// Bangumi 的令牌存在 `token_vault` 里；为空时用系统自带的（Windows 的凭据管理器，别的平台不存）。
    #[uniffi::constructor]
    pub fn new(
        cache_dir: Option<String>,
        data_dir: Option<String>,
        listener: Arc<dyn Listener>,
        token_vault: Option<Arc<dyn TokenVault>>,
    ) -> Arc<Self> {
        let dirs = Dirs {
            cache: cache_dir.map(PathBuf::from),
            data: data_dir.map(PathBuf::from),
        };
        let runtime = Runtime::start(
            move || {
                let mut engine = NkuplayEngine::built_in(dirs);
                if let Some(vault) = token_vault {
                    engine.store_tokens_in(Arc::new(Vault(vault)));
                }
                engine
            },
            Relay(listener),
        );
        Arc::new(Self {
            runtime: Mutex::new(Some(runtime)),
        })
    }

    /// 排进一条命令，不等它执行；失败时由 [`Listener::failed`] 告诉。停下以后什么也不做。
    pub fn send(&self, command: Command) {
        if let Some(runtime) = self
            .runtime
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .as_ref()
        {
            runtime.send(command);
        }
    }

    /// 排进一条用 JSON 写的命令，例如 `{"command":"seek","fraction":0.5}`：调试和自动测试用。
    pub fn send_json(&self, json: String) -> Result<(), FfiError> {
        let command = serde_json::from_str(&json).map_err(|error| FfiError::BadCommand {
            reason: error.to_string(),
        })?;
        self.send(command);
        Ok(())
    }

    /// 停下引擎：记下看到哪里，关掉播放器，等引擎线程结束（最多 5 秒）。应用退出时调用，
    /// 调用前先 [`detach_video`]。之后再调用什么也不做。
    pub fn stop(&self) {
        let runtime = self
            .runtime
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .take();
        if let Some(runtime) = runtime {
            runtime.stop();
        }
    }
}

/// 本地文件 `path` 的地址，和引擎自己写的一模一样：媒体库按地址认文件，
/// 界面自己拼的地址编码稍有不同，看过的进度就对不上。
#[uniffi::export]
pub fn file_source(path: String) -> MediaSource {
    MediaSource::file(path)
}

/// 数据文件夹从 `old` 搬到 `new`，在创建 [`Engine`] 之前调用，返回这次该用的文件夹：
/// `new` 已经在就用它（`old` 不动）；只有 `old` 在就整个改名过去，搬不动（文件被占）
/// 这次接着用 `old`、下次再试；都不在用 `new`。
#[uniffi::export]
pub fn move_data_folder(old: String, new: String) -> String {
    nkuplay_core::move_data(&PathBuf::from(old), &PathBuf::from(new))
        .to_string_lossy()
        .into_owned()
}

/// Android：应用的私有文件夹（`Context.filesDir`），mpv 的配置和字体放在它下面。
/// 在 [`start_player`] 之前调用；别的平台什么也不做。
#[uniffi::export]
pub fn set_player_files_dir(path: String) {
    #[cfg(target_os = "android")]
    nkuplay_mpv::set_files_dir(PathBuf::from(path));
    #[cfg(not(target_os = "android"))]
    let _ = path;
}

/// 启动播放内核（加载 libmpv）。在挂画面之前调用；已经启动过则什么也不做。
#[uniffi::export]
pub fn start_player() -> Result<(), FfiError> {
    nkuplay_mpv::start().map_err(|reason| FfiError::PlayerUnavailable { reason })
}

/// 正在用的 libmpv 的版本，例如 `v0.42.0`；没有启动时为空。
#[uniffi::export]
pub fn player_version() -> Option<String> {
    nkuplay_mpv::version()
}

/// 以后画面画进 XAML 的 `SwapChainPanel`：`panel` 是它的 `ISwapChainPanelNative` 指针，
/// `width` × `height` 是它的像素尺寸，`scale` 是显示缩放（`XamlRoot.RasterizationScale`）。
/// 在面板的界面线程上调用（交换链要在这个线程上设给面板）；挂上期间界面保证面板存活。
#[uniffi::export]
pub fn attach_swap_chain_panel(panel: u64, width: u32, height: u32, scale: f64) {
    nkuplay_mpv::attach(
        nkuplay_mpv::Surface::SwapChainPanel(panel),
        width,
        height,
        scale,
    );
}

/// 以后画面画进一个 Win32 窗口（`HWND`）的客户区。
#[uniffi::export]
pub fn attach_window(window: i64, width: u32, height: u32) {
    nkuplay_mpv::attach(
        nkuplay_mpv::Surface::Window(window as isize),
        width,
        height,
        1.0,
    );
}

/// 显示视频的表面换了像素尺寸或显示缩放。
#[uniffi::export]
pub fn resize_video(width: u32, height: u32, scale: f64) {
    nkuplay_mpv::resize(width, height, scale);
}

/// 放开显示视频的表面；返回后界面就可以释放它了。
#[uniffi::export]
pub fn detach_video() {
    nkuplay_mpv::detach();
}

/// 打开（`shown` 为真）或关掉视频轨。安卓切到后台时没有显示画面的表面，mpv 会一直等着画，
/// 就先关掉视频轨只放声音，回到前台再打开。
#[uniffi::export]
pub fn show_video_track(shown: bool) {
    nkuplay_mpv::set_property("vid", if shown { "auto" } else { "no" });
}

/// 屏幕要刷新了（XAML 的 `CompositionTarget.Rendering` 等帧时钟每帧调一次）。
#[uniffi::export]
pub fn frame() {
    nkuplay_mpv::frame();
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::mpsc::{Receiver, Sender, channel};
    use std::time::Duration;

    /// 把听到的状态转进通道。
    struct Ears(Mutex<Sender<State>>, Mutex<Sender<String>>);

    impl Listener for Ears {
        fn state(&self, state: State) {
            let _ = self.0.lock().unwrap().send(state);
        }
        fn playback(&self, _playback: Playback) {}
        fn effect(&self, _effect: Effect) {}
        fn failed(&self, _command: Command, error: CommandError) {
            let _ = self.1.lock().unwrap().send(error.code);
        }
    }

    fn until(states: &Receiver<State>, wanted: impl Fn(&State) -> bool) {
        loop {
            let state = states
                .recv_timeout(Duration::from_secs(5))
                .expect("the engine said what was expected");
            if wanted(&state) {
                return;
            }
        }
    }

    #[test]
    fn commands_reach_the_engine_and_changes_come_back() {
        let (states, heard) = channel();
        let (failures, failed) = channel();
        let engine = Engine::new(
            None,
            None,
            Arc::new(Ears(Mutex::new(states), Mutex::new(failures))),
            None,
        );
        until(&heard, |_| true);
        engine.send(Command::SetVolume { volume: 0.25 });
        until(&heard, |state| state.volume_percent == 25);
        engine
            .send_json(r#"{"command":"toggle_mute"}"#.into())
            .unwrap();
        until(&heard, |state| state.muted);
        assert!(matches!(
            engine.send_json("{}".into()),
            Err(FfiError::BadCommand { .. })
        ));
        engine.send(Command::SetVolume { volume: f64::NAN });
        assert_eq!(
            failed.recv_timeout(Duration::from_secs(5)).unwrap(),
            "invalid_volume"
        );
        engine.stop();
        engine.stop();
    }
}
