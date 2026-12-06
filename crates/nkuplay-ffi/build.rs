//! Windows 上把透明光标（resources/cursor，播放页沉浸时用）编进 nkuplay_ffi.dll 的资源里。
//! WinUI 没有“不显示指针”的光标；exe 的资源归 Windows App SDK 生成的清单管，放不进去，所以放在这个 dll 里。

fn main() {
    let msvc = std::env::var("CARGO_CFG_TARGET_ENV").as_deref() == Ok("msvc");
    if !msvc {
        return;
    }
    let root =
        std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../../resources/cursor/cursor.res");
    println!("cargo:rerun-if-changed={}", root.display());
    // MSVC 的链接器直接收 .res 文件。
    println!("cargo:rustc-link-arg-cdylib={}", root.display());
}
