//! 不靠任何界面框架，开一个普通窗口用 `nkuplay-mpv` 播放视频，并画一串测试弹幕：
//! 用来确认播放内核和弹幕离开 Bern 以后照样能用。
//!
//! ```text
//! cargo run -p nkuplay-mpv --example play -- <视频文件> [--quit-after 秒] [--shot 图片.jpg]
//! ```
//!
//! 空格暂停 / 继续，左右键快退快进 5 秒，D 显示 / 隐藏弹幕，Esc 退出。
//! `--quit-after` 到时自动退出；同时给了 `--shot` 的话，退出前一秒把窗口里的画面（含弹幕）存下来。
//! 退出时打印最后一次收到的播放状态。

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
    use nkuplay_mpv::{DanmakuComment, DanmakuMode, Observation, Phase, Surface};
    use std::sync::atomic::{AtomicBool, AtomicI64, Ordering};
    use std::sync::{Arc, Mutex};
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

    /// 观察者最后报的：暂停着没有、播到第几毫秒。窗口过程里按键要用。
    static PAUSED: AtomicBool = AtomicBool::new(false);
    static POSITION: AtomicI64 = AtomicI64::new(0);
    static DANMAKU: AtomicBool = AtomicBool::new(true);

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

    /// 两分钟的测试弹幕：每 0.25 秒一条，滚动、顶部、底部轮着来，颜色也轮着换。
    fn test_danmaku() -> Vec<DanmakuComment> {
        const COLORS: [u32; 4] = [0xFFFFFF, 0xFFD000, 0x66CCFF, 0xFF6688];
        (0..480)
            .map(|n| DanmakuComment {
                time: n as f64 * 0.25,
                mode: match n % 10 {
                    3 => DanmakuMode::Top,
                    7 => DanmakuMode::Bottom,
                    _ => DanmakuMode::Scroll,
                },
                color: COLORS[n % COLORS.len()],
                text: format!("测试弹幕 {n} 号 Danmaku"),
            })
            .collect()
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
                nkuplay_mpv::resize(width, height);
                LRESULT(0)
            }
            WM_KEYDOWN => {
                let position = POSITION.load(Ordering::Relaxed);
                match wparam.0 {
                    // 空格
                    0x20 => {
                        if PAUSED.load(Ordering::Relaxed) {
                            nkuplay_mpv::play();
                        } else {
                            nkuplay_mpv::pause();
                        }
                    }
                    // 左、右
                    0x25 => nkuplay_mpv::seek((position - 5000).max(0)),
                    0x27 => nkuplay_mpv::seek(position + 5000),
                    // D
                    0x44 => {
                        let visible = !DANMAKU.fetch_xor(true, Ordering::Relaxed);
                        nkuplay_mpv::show_danmaku(visible);
                    }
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
        nkuplay_mpv::start()?;
        println!(
            "libmpv {}",
            nkuplay_mpv::version().unwrap_or_else(|| "?".into())
        );

        // 每次阶段变了打印一行；最后一次的留着，退出时打印。
        let last: Arc<Mutex<Option<Observation>>> = Arc::new(Mutex::new(None));
        let seen = Arc::clone(&last);
        nkuplay_mpv::observe(move |observation| {
            PAUSED.store(observation.phase == Phase::Paused, Ordering::Relaxed);
            POSITION.store(observation.position_ms, Ordering::Relaxed);
            let mut last = seen.lock().unwrap();
            if last.as_ref().map(|o| o.phase) != Some(observation.phase) {
                println!(
                    "phase {:?} at {} ms of {:?}{}",
                    observation.phase,
                    observation.position_ms,
                    observation.duration_ms,
                    observation
                        .error
                        .as_deref()
                        .map(|e| format!(" ({e})"))
                        .unwrap_or_default()
                );
            }
            *last = Some(observation);
        });

        let window = create_window(&format!("Nkuplay play — {}", options.file))?;
        let mut client = RECT::default();
        // SAFETY: `window` 刚创建，还活着。
        unsafe { GetClientRect(window, &mut client) }
            .map_err(|error| format!("no client size: {error}"))?;
        nkuplay_mpv::attach(
            Surface::Window(window.0 as isize),
            (client.right - client.left) as u32,
            (client.bottom - client.top) as u32,
        );
        nkuplay_mpv::set_danmaku(test_danmaku(), 0.0);
        nkuplay_mpv::show_danmaku(true);
        nkuplay_mpv::load(&options.file);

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

        nkuplay_mpv::detach();
        nkuplay_mpv::shutdown();
        match last.lock().unwrap().as_ref() {
            Some(o) => println!(
                "last: phase {:?}, {} ms of {:?}, volume {:.2}, seekable {}",
                o.phase, o.position_ms, o.duration_ms, o.volume, o.seekable
            ),
            None => println!("last: nothing was observed"),
        }
        Ok(())
    }
}
