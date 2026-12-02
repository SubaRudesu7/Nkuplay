# 编 nkuplay-ffi，生成各平台界面用的绑定，放进 target\bindings\<语言>。
#
#   powershell -File scripts\bindings.ps1            # Kotlin、Swift、Python、C#
#   powershell -File scripts\bindings.ps1 csharp     # 只要其中几种
#
# C# 用 uniffi-bindgen-cs，版本要和 Cargo.toml 里的 uniffi 对上；没装时装进 target\tools：
#   cargo install uniffi-bindgen-cs --git https://github.com/NordSecurity/uniffi-bindgen-cs --tag v0.12.0+v0.32.0 --root target\tools --locked

param([string[]] $Languages = @("kotlin", "swift", "python", "csharp"))

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

cargo build -p nkuplay-ffi
if (-not $?) { exit 1 }
$library = "target\debug\nkuplay_ffi.dll"

foreach ($language in $Languages) {
    $out = "target\bindings\$language"
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    switch ($language) {
        "csharp" {
            $tool = "target\tools\bin\uniffi-bindgen-cs.exe"
            if (-not (Test-Path $tool)) { throw "没有 $tool，按本文件开头的命令装上" }
            & $tool --library $library --out-dir $out
        }
        "python" {
            # 生成的两个模块互相用相对导入，要放在一个包里，动态库放在旁边。
            cargo run -q -p nkuplay-bindgen -- generate --library $library --language python --out-dir "$out\nkuplay"
            New-Item -ItemType File -Force "$out\nkuplay\__init__.py" | Out-Null
            Copy-Item $library "$out\nkuplay\"
        }
        default {
            cargo run -q -p nkuplay-bindgen -- generate --library $library --language $language --out-dir $out --no-format
        }
    }
    if (-not $?) { exit 1 }
    Write-Output "$language -> $out"
}
