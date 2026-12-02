//! 不靠任何界面框架，开一个普通窗口，通过运行时（`nkuplay_core::runtime`）让引擎播放视频：
//! 命令、播放器状态、定时记进度、断点续播、弹幕文件都走正式的那一套，界面只管窗口和按键。
//!
//! ```text
//! cargo run -p nkuplay-core --example play -- <视频文件> [--quit-after 秒] [--shot 图片.jpg]
//! ```
//!
//! 空格暂停 / 继续，左右键快退快进，D 显示 / 隐藏弹幕，M 静音，Esc 退出。
//! `--quit-after` 到时自动退出；同时给了 `--shot` 的话，退出前一秒把窗口里的画面（含弹幕）存下来。
//! 媒体库和进度存在临时文件夹的 `nkuplay-play-example` 里，不碰正式的数据；
//! 同一个文件看过 10 秒以上，再打开时从上次的位置接着播。

#[cfg(not(windows))]
fn main() {
    eprintln!("这个例子只在 Windows 上能跑");
}

#[cfg(windows)]
fn main() {
    if let Err(reason) = windows_main::run() {
        eprintln!("play: {reason}");
        std::process::exit(1);
    }
}

#[cfg(windows)]
mod windows_main {
    use nkuplay_core::runtime::{Listener, Runtime};
    use nkuplay_core::{Dirs, NkuplayEngine};
    use nkuplay_mpv::Surface;
    use nkuplay_protocol::{
        Command, CommandError, Effect, MediaSource, PlayPhase, Playback, State,
    };
    use std::cell::RefCell;
    use std::path::Path;
    use std::time::{Duration, Instant};
    use windows::Win32::Foundation::{HINSTANCE, HWND, LPARAM, LRESULT, RECT, WPARAM};
    use windows::Win32::System::LibraryLoader::GetModuleHandleW;
    use windows::Win32::UI::WindowsAndMessaging::{
        CW_USEDEFAULT, CreateWindowExW, DefWindowProcW, DestroyWindow, DispatchMessageW,
        GetClientRect, IDC_ARROW, LoadCursorW, MSG, PM_REMOVE, PeekMessageW, PostQuitMessage,
        RegisterClassW, TranslateMessage, WINDOW_EX_STYLE, WM_DESTROY, WM_KEYDOWN, WM_QUIT,
        WM_SIZE, WNDCLASSW, WS_OVERLAPPEDWINDOW, WS_VISIBLE,
    };
    use windows::core::{HSTRING, w};

    thread_local! {
        /// 窗口过程里按键要发命令；窗口和运行时都在主线程上。
        static RUNTIME: RefCell<Option<Runtime>> = const { RefCell::new(None) };
    }

    fn send(command: Command) {
        RUNTIME.with_borrow(|runtime| {
            if let Some(runtime) = runtime {
                runtime.send(command);
            }
        });
    }

    struct Options {
        file: String,
        quit_after: Option<f64>,
        shot: Option<String>,
    }

    fn options() -> Result<Options, String> {
        let mut args = std::env::args().skip(1);
        let mut file = None;
        let mut quit_after = None;
        let mut shot = None;
        while let Some(arg) = args.next() {
            match arg.as_str() {
                "--quit-after" => {
                    let seconds = args.next().ok_or("--quit-after 后面要写秒数")?;
                    quit_after = Some(seconds.parse().map_err(|_| "--quit-after 要写数字")?);
                }
                "--shot" => shot = Some(args.next().ok_or("--shot 后面要写图片路径")?),
                _ if file.is_none() => file = Some(arg),
                _ => return Err(format!("多出来的参数：{arg}")),
            }
        }
        Ok(Options {
            file: file.ok_or("要给一个视频文件")?,
            quit_after,
            shot,
        })
    }

    /// 两分钟的测试弹幕，写成弹弹play 的 xml：每 0.25 秒一条，滚动、顶部、底部轮着来。
    fn write_test_danmaku(path: &Path) -> Result<(), String> {
        const COLORS: [u32; 4] = [0xFFFFFF, 0xFFD000, 0x66CCFF, 0xFF6688];
        let mut xml = String::from("<?xml version=\"1.0\" encoding=\"UTF-8\"?><i>");
        for n in 0..480 {
            let mode = match n % 10 {
                3 => 5,
                7 => 4,
                _ => 1,
            };
            let time = n as f64 * 0.25;
            let color = COLORS[n % COLORS.len()];
            xml.push_str(&format!(
                "<d p=\"{time},{mode},25,{color}\">测试弹幕 {n} 号 Danmaku</d>"
            ));
        }
        xml.push_str("</i>");
        std::fs::write(path, xml).map_err(|error| format!("{}: {error}", path.display()))
    }

    /// 打印引擎交出来的、这个例子关心的那几样。
    struct Printer;

    impl Listener for Printer {
        fn state(&self, state: &State) {
            println!(
                "state: video {}, danmaku {:?} ({} 条), title {:?}, volume {}%{}",
                state.has_video,
                state.danmaku,
                state.danmaku_count,
                state.play_title,
                state.volume_percent,
                if state.muted { " muted" } else { "" }
            );
        }

        fn playback(&self, playback: &Playback) {
            // 位置每 100 毫秒就变，只在阶段变了时打印。
            thread_local! {
                static LAST: std::cell::Cell<Option<PlayPhase>> = const { std::cell::Cell::new(None) };
            }
            if LAST.get() != Some(playback.phase) {
                LAST.set(Some(playback.phase));
                println!(
                    "playback: {:?} at {} ms of {:?}",
                    playback.phase, playback.position_ms, playback.duration_ms
                );
            }
        }

        fn effect(&self, effect: Effect) {
            println!("effect: {effect:?}");
        }

        fn failed(&self, command: &Command, error: &CommandError) {
            println!("failed: {command:?}: {error}");
        }
    }

    unsafe extern "system" fn window_proc(
        window: HWND,
        message: u32,
        wparam: WPARAM,
        lparam: LPARAM,
    ) -> LRESULT {
        match message {
            WM_SIZE => {
                let width = (lparam.0 & 0xFFFF) as u32;
                let height = ((lparam.0 >> 16) & 0xFFFF) as u32;
                nkuplay_mpv::resize(width, height, 1.0);
                LRESULT(0)
            }
            WM_KEYDOWN => {
                match wparam.0 {
                    // 空格、左、右、D、M
                    0x20 => send(Command::TogglePlay {}),
                    0x25 => send(Command::SeekSteps { steps: -1 }),
                    0x27 => send(Command::SeekSteps { steps: 1 }),
                    0x44 => send(Command::ToggleDanmaku {}),
                    0x4D => send(Command::ToggleMute {}),
                    // Esc
                    // SAFETY: `window` 是这个线程创建的窗口。
                    0x1B => unsafe {
                        let _ = DestroyWindow(window);
                    },
                    _ => {}
                }
                LRESULT(0)
            }
            WM_DESTROY => {
                // SAFETY: 在窗口所在的线程上调用。
                unsafe { PostQuitMessage(0) };
                LRESULT(0)
            }
            // SAFETY: 其他消息交给系统的默认处理。
            _ => unsafe { DefWindowProcW(window, message, wparam, lparam) },
        }
    }

    fn create_window(title: &str) -> Result<HWND, String> {
        fn failed(what: &str) -> impl Fn(windows::core::Error) -> String + '_ {
            move |error| format!("{what}: {error}")
        }
        // SAFETY: 普通的 Win32 调用；类名和标题在调用期间有效。
        unsafe {
            let instance: HINSTANCE = GetModuleHandleW(None)
                .map_err(failed("no module handle"))?
                .into();
            let class = WNDCLASSW {
                lpfnWndProc: Some(window_proc),
                hInstance: instance,
                hCursor: LoadCursorW(None, IDC_ARROW).map_err(failed("no cursor"))?,
                lpszClassName: w!("NkuplayPlayExample"),
                ..Default::default()
            };
            if RegisterClassW(&class) == 0 {
                return Err("the window class was not registered".into());
            }
            CreateWindowExW(
                WINDOW_EX_STYLE(0),
                w!("NkuplayPlayExample"),
                &HSTRING::from(title),
                WS_OVERLAPPEDWINDOW | WS_VISIBLE,
                CW_USEDEFAULT,
                CW_USEDEFAULT,
                1280,
                760,
                None,
                None,
                Some(instance),
                None,
            )
            .map_err(failed("no window"))
        }
    }

    pub fn run() -> Result<(), String> {
        let options = options()?;
        let video = std::fs::canonicalize(&options.file)
            .map_err(|error| format!("{}: {error}", options.file))?;
        let folder = std::env::temp_dir().join("nkuplay-play-example");
        let data = folder.join("data");
        std::fs::create_dir_all(&data).map_err(|error| format!("{}: {error}", data.display()))?;
        let danmaku = folder.join("test-danmaku.xml");
        write_test_danmaku(&danmaku)?;

        // 先启动播放内核再挂窗口：没启动时挂上什么也不做。引擎里再启动一次也没关系。
        nkuplay_mpv::start()?;
        println!(
            "libmpv {}",
            nkuplay_mpv::version().unwrap_or_else(|| "?".into())
        );
        let dirs = Dirs {
            cache: Some(folder.join("cache")),
            data: Some(data),
        };
        let runtime = Runtime::start(move || NkuplayEngine::built_in(dirs), Printer);
        RUNTIME.set(Some(runtime));

        let window = create_window(&format!("Nkuplay play — {}", video.display()))?;
        let mut client = RECT::default();
        // SAFETY: `window` 刚创建，还活着。
        unsafe { GetClientRect(window, &mut client) }
            .map_err(|error| format!("no client size: {error}"))?;
        nkuplay_mpv::attach(
            Surface::Window(window.0 as isize),
            (client.right - client.left) as u32,
            (client.bottom - client.top) as u32,
            1.0,
        );
        send(Command::OpenFile {
            file: MediaSource::file(&video),
        });
        send(Command::LoadDanmakuFile {
            file: MediaSource::file(&danmaku),
        });

        let started = Instant::now();
        let mut shot_taken = false;
        let mut message = MSG::default();
        'run: loop {
            // SAFETY: 在创建窗口的线程上取这个线程的消息。
            unsafe {
                while PeekMessageW(&mut message, None, 0, 0, PM_REMOVE).as_bool() {
                    if message.message == WM_QUIT {
                        break 'run;
                    }
                    let _ = TranslateMessage(&message);
                    DispatchMessageW(&message);
                }
            }
            // 真正的界面用系统的帧时钟；这里粗略地每 8 毫秒要一帧，交换链呈现时等垂直同步。
            nkuplay_mpv::frame();
            std::thread::sleep(Duration::from_millis(8));

            let elapsed = started.elapsed().as_secs_f64();
            if let Some(quit_after) = options.quit_after {
                if let Some(shot) = &options.shot
                    && !shot_taken
                    && elapsed >= quit_after - 1.0
                {
                    shot_taken = true;
                    // `window`：按窗口里看到的样子存，含字幕和 OSD（弹幕画在 OSD 上）。
                    nkuplay_mpv::command(&["screenshot-to-file", shot, "window"]);
                    println!("shot {shot}");
                }
                if elapsed >= quit_after {
                    // SAFETY: `window` 是这个线程创建的窗口。
                    let _ = unsafe { DestroyWindow(window) };
                }
            }
        }

        // 先让内核放开窗口，再停下引擎：引擎记下看到哪里，然后关掉播放器。
        nkuplay_mpv::detach();
        if let Some(runtime) = RUNTIME.take() {
            runtime.stop();
        }
        println!("stopped");
        Ok(())
    }
}
