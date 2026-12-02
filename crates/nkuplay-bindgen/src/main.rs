//! UniFFI 的绑定生成器，版本和 `nkuplay-ffi` 用的一致。按库生成（读编好的 `nkuplay_ffi` 动态库）：
//!
//! ```text
//! cargo build -p nkuplay-ffi
//! cargo run -p nkuplay-bindgen -- generate --library target/debug/nkuplay_ffi.dll --language kotlin --out-dir target/bindings/kotlin
//! ```
//!
//! C# 用另装的 `uniffi-bindgen-cs`（v0.12.0+v0.32.0），参数相同。

fn main() {
    uniffi::uniffi_bindgen_main()
}
