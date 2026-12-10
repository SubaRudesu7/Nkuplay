//! 有 libmpv 内核的平台（Windows、Android）打上 `kernel` 标记，代码里用 `#[cfg(kernel)]`，
//! 不用每处都写一遍平台列表。其他平台上内核的函数什么也不做。

fn main() {
    println!("cargo::rustc-check-cfg=cfg(kernel)");
    let os = std::env::var("CARGO_CFG_TARGET_OS").unwrap_or_default();
    if os == "windows" || os == "android" {
        println!("cargo::rustc-cfg=kernel");
    }
}
