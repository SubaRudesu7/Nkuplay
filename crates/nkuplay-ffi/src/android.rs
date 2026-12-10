//! Android 才有的 JNI 入口。别的接口都经 UniFFI（Kotlin 用 JNA 调），只有两件事要 JNI：
//! 拿到 Java 虚拟机（mpv 的 mediacodec 硬解要），以及把 `android.view.Surface` 换成
//! `ANativeWindow`（UniFFI 传不了 Java 对象）。
//!
//! Kotlin 那边要先 `System.loadLibrary("nkuplay_ffi")`（这样才会调 [`JNI_OnLoad`]），
//! 再用 UniFFI 生成的绑定；两边用的是同一个已加载的库。

use std::ffi::{CString, c_char, c_int, c_void};
use std::io::BufRead;
use std::os::fd::FromRawFd;

/// `JNI_VERSION_1_6`。
const JNI_VERSION: i32 = 0x0001_0006;
/// `ANDROID_LOG_WARN`。
const LOG_WARN: c_int = 5;

#[link(name = "android")]
unsafe extern "C" {
    /// 给 Java 的 Surface 拿一个 `ANativeWindow`，加一次引用（用完要 `ANativeWindow_release`）。
    fn ANativeWindow_fromSurface(env: *mut c_void, surface: *mut c_void) -> *mut c_void;
}

#[link(name = "log")]
unsafe extern "C" {
    fn __android_log_write(priority: c_int, tag: *const c_char, text: *const c_char) -> c_int;
}

unsafe extern "C" {
    fn pipe(fds: *mut c_int) -> c_int;
    fn dup2(old: c_int, new: c_int) -> c_int;
}

/// 系统加载这个库时调用：记下 Java 虚拟机，把标准错误接到 logcat。
///
/// # Safety
/// 只由 Java 虚拟机在 `System.loadLibrary` 时调用，`vm` 是有效的 `JavaVM*`。
#[unsafe(no_mangle)]
pub unsafe extern "system" fn JNI_OnLoad(vm: *mut c_void, _reserved: *mut c_void) -> i32 {
    stderr_to_logcat();
    nkuplay_mpv::set_java_vm(vm);
    JNI_VERSION
}

/// 安卓上标准错误没人看：引擎和内核的报错（`eprintln!`）都写在那里。换成一根管子，
/// 另开一个线程一行一行转进 logcat（标签 `Nkuplay`）。
fn stderr_to_logcat() {
    let mut fds = [0; 2];
    // SAFETY: `fds` 能放下两个文件描述符；2 号（标准错误）换成管子的写端。
    if unsafe { pipe(fds.as_mut_ptr()) } != 0 || unsafe { dup2(fds[1], 2) } < 0 {
        return;
    }
    // SAFETY: 读端是刚建的、只归这里用。
    let reader = unsafe { std::fs::File::from_raw_fd(fds[0]) };
    let _ = std::thread::Builder::new()
        .name("Nkuplay stderr".into())
        .spawn(move || {
            let mut reader = std::io::BufReader::new(reader);
            let mut line = Vec::new();
            while reader
                .read_until(b'\n', &mut line)
                .is_ok_and(|read| read > 0)
            {
                let text = String::from_utf8_lossy(&line).trim_end().replace('\0', " ");
                if let Ok(text) = CString::new(text) {
                    // SAFETY: 两个字符串都以 NUL 结尾，调用期间有效。
                    unsafe { __android_log_write(LOG_WARN, c"Nkuplay".as_ptr(), text.as_ptr()) };
                }
                line.clear();
            }
        });
}

/// Kotlin 的 `io.github.subarudesu7.nkuplay.player.NativeVideo.attach(surface, width, height)`：
/// 以后画面画进 `surface`，`width` × `height` 是它的像素尺寸。Surface 建好（`surfaceCreated`）
/// 后调用；Surface 销毁前调 `detach_video`。
///
/// # Safety
/// 只由 Java 虚拟机调用：`env` 是这个线程的 `JNIEnv*`，`surface` 是 `android.view.Surface`。
#[unsafe(no_mangle)]
pub unsafe extern "system" fn Java_io_github_subarudesu7_nkuplay_player_NativeVideo_attach(
    env: *mut c_void,
    _this: *mut c_void,
    surface: *mut c_void,
    width: i32,
    height: i32,
) {
    // SAFETY: `env`、`surface` 由 Java 虚拟机给出，调用期间有效。
    let window = unsafe { ANativeWindow_fromSurface(env, surface) };
    if window.is_null() {
        eprintln!("nkuplay-ffi: the Surface has no native window");
        return;
    }
    // 内核接过这次引用，放开时释放。
    nkuplay_mpv::attach(
        nkuplay_mpv::Surface::AndroidWindow(window as usize),
        width.max(1) as u32,
        height.max(1) as u32,
        1.0,
    );
}
