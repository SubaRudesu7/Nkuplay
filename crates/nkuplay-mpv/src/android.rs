//! Android 才要的：Java 虚拟机（mediacodec 硬解用）、mpv 的配置文件夹和字体。
//!
//! Android 上的 libass 没有系统字体服务，只认配置文件夹里 `fonts` 下的字体，所以启动内核前
//! 在应用的私有文件夹里建 `mpv/fonts`，放一个指向系统思源黑体的链接（不复制，那个文件很大）。

use std::ffi::{CString, c_void};
use std::path::{Path, PathBuf};
use std::sync::OnceLock;
use std::sync::atomic::{AtomicUsize, Ordering};

/// 字幕、OSD 和弹幕用的字体名。
pub const FONT_FAMILY: &str = nkuplay_danmaku::FONTS[0].0;

static JAVA_VM: AtomicUsize = AtomicUsize::new(0);
static FILES: OnceLock<PathBuf> = OnceLock::new();

/// 记下 Java 虚拟机（`JNI_OnLoad` 给的 `JavaVM*`）。要在 [`crate::start`] 之前调用。
pub fn set_java_vm(vm: *mut c_void) {
    JAVA_VM.store(vm as usize, Ordering::Release);
}

/// 记下的 Java 虚拟机；没有时为空。
pub(crate) fn java_vm() -> Option<*mut c_void> {
    let vm = JAVA_VM.load(Ordering::Acquire);
    (vm != 0).then_some(vm as *mut c_void)
}

/// 记下应用的私有文件夹（`Context.getFilesDir()`）；mpv 的配置文件夹放在它下面的 `mpv` 里。
/// 要在 [`crate::start`] 之前调用，只有第一次有效。
pub fn set_files_dir(dir: PathBuf) {
    let _ = FILES.set(dir);
}

/// mpv 的配置文件夹，字体放好了；没给私有文件夹、或者建不出来时为空（那样字幕和弹幕画不出中文）。
pub(crate) fn config_dir() -> Option<CString> {
    let dir = FILES.get()?.join("mpv");
    if let Err(error) = prepare_fonts(&dir) {
        eprintln!(
            "nkuplay-mpv: fonts are not ready in {}: {error}",
            dir.display()
        );
    }
    CString::new(dir.to_str()?).ok()
}

/// 在 `dir/fonts` 里放好弹幕能选的字体（思源黑体、思源宋体）：没有就建一个指向系统字体的链接。
fn prepare_fonts(dir: &Path) -> std::io::Result<()> {
    let fonts = dir.join("fonts");
    std::fs::create_dir_all(&fonts)?;
    for (_, file) in nkuplay_danmaku::FONTS {
        let system = Path::new(file);
        let Some(name) = system.file_name() else {
            continue;
        };
        let link = fonts.join(name);
        if link.exists() || !system.is_file() {
            continue;
        }
        // 指向的文件不在了的旧链接先删掉。
        let _ = std::fs::remove_file(&link);
        std::os::unix::fs::symlink(system, &link)?;
    }
    Ok(())
}
