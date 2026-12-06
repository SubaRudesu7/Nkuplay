# 编 nkuplay-ffi，生成各平台界面用的绑定，放进 target\bindings\<语言>。
#
#   powershell -File scripts\bindings.ps1            # Kotlin、Swift、Python、C#
#   powershell -File scripts\bindings.ps1 csharp     # 只要其中几种
#   powershell -File scripts\bindings.ps1 csharp -Release   # 发版用：引擎按 release 编
#
# C# 用 uniffi-bindgen-cs，版本要和 Cargo.toml 里的 uniffi 对上。先找 target\tools，再找 PATH；
# 都没有时装进 target\tools：
#   cargo install uniffi-bindgen-cs --git https://github.com/NordSecurity/uniffi-bindgen-cs --tag v0.12.0+v0.32.0 --root target\tools --locked
#
# 这个文件要存成带 BOM 的 UTF-8：Windows PowerShell 5.1 把没有 BOM 的按 GBK 读，中文注释会吞掉下一行。

param([string[]] $Languages = @("kotlin", "swift", "python", "csharp"), [switch] $Release)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# 运行一个外部命令，失败就整个停下。传给它的 `--` 要加引号，不然 PowerShell 当成自己的记号吞掉。
function Invoke-Checked {
    $command, $rest = $args
    & $command @rest
    if ($LASTEXITCODE -ne 0) { throw "$command 失败了（退出码 $LASTEXITCODE）" }
}

if ($Release) {
    Invoke-Checked cargo build -p nkuplay-ffi --release
    $library = "target\release\nkuplay_ffi.dll"
} else {
    Invoke-Checked cargo build -p nkuplay-ffi
    $library = "target\debug\nkuplay_ffi.dll"
}

foreach ($language in $Languages) {
    $out = "target\bindings\$language"
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    switch ($language) {
        "csharp" {
            $tool = "target\tools\bin\uniffi-bindgen-cs.exe"
            if (-not (Test-Path $tool)) {
                $found = Get-Command uniffi-bindgen-cs -ErrorAction SilentlyContinue
                if (-not $found) { throw "没有 uniffi-bindgen-cs，按本文件开头的命令装上" }
                $tool = $found.Source
            }
            Invoke-Checked $tool --library $library --out-dir $out
        }
        "python" {
            # 生成的两个模块互相用相对导入，要放在一个包里，动态库放在旁边。
            Invoke-Checked cargo run -q -p nkuplay-bindgen '--' generate --library $library --language python --out-dir "$out\nkuplay"
            New-Item -ItemType File -Force "$out\nkuplay\__init__.py" | Out-Null
            Copy-Item $library "$out\nkuplay\"
        }
        default {
            Invoke-Checked cargo run -q -p nkuplay-bindgen '--' generate --library $library --language $language --out-dir $out --no-format
        }
    }
    Write-Output "$language -> $out"
}
