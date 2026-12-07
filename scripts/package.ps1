# 打发版用的两个包，放进 target\package：
#   Nkuplay-<版本>-win-x64.zip     解压就能用（.NET 运行时、Windows App SDK、libmpv 都在里面）
#   Nkuplay-<版本>-win-x64-setup.exe  Inno Setup 7 打的中文安装包（installer\Nkuplay.iss）
#
#   powershell -File scripts\package.ps1             # 两个都打
#   powershell -File scripts\package.ps1 -SkipSetup  # 只打压缩包
#
# 要先有 third_party\libmpv\libmpv-2.dll。凭证（弹弹play、TMDB、Bangumi）编译时从环境变量读，没有的话照样能打，
# 只是对应的功能用不了。ISCC.exe 按 -Iscc 参数、环境变量 ISCC、Inno Setup 7 的默认位置依次找。
#
# 这个文件要存成带 BOM 的 UTF-8：Windows PowerShell 5.1 把没有 BOM 的按 GBK 读，中文注释会吞掉下一行。

param([switch] $SkipSetup, [string] $Iscc = $env:ISCC)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Invoke-Checked {
    $command, $rest = $args
    & $command @rest
    if ($LASTEXITCODE -ne 0) { throw "$command 失败了（退出码 $LASTEXITCODE）" }
}

$project = "apps\windows\Nkuplay\Nkuplay.csproj"
$version = ([xml](Get-Content -Raw -Encoding UTF8 $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "$project 里没有 Version" }

$libmpv = "third_party\libmpv"
if (-not (Test-Path "$libmpv\libmpv-2.dll")) { throw "没有 $libmpv\libmpv-2.dll，按 README 下载 libmpv" }

$out = "target\package"
$app = "$out\Nkuplay"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }

# 自带 .NET 运行时发布，用户不用另装。编前会按 release 编引擎、生成绑定（工程里的 BuildEngine）。
# 带冒号的参数要加引号：传给函数时会被拆成 `-p:` 和 `Platform=x64`，PowerShell 7 不会再拼回去。
Invoke-Checked dotnet publish $project -c Release "-p:Platform=x64" --self-contained true -o $app

# 调试符号和读调试符号的 DiaSymReader 不发。
Get-ChildItem $app -Recurse -Filter *.pdb | Remove-Item -Force
Remove-Item "$app\Microsoft.DiaSymReader.Native.amd64.dll" -ErrorAction SilentlyContinue
# WinUI 自带 80 多种语言的系统文字（.mui），工程里的 SatelliteResourceLanguages 管不到；只留中文和英文。
$keep = "zh-CN", "zh-TW", "en-us", "en-GB"
Get-ChildItem $app -Directory | Where-Object {
    $files = @(Get-ChildItem $_.FullName -Recurse -File)
    $keep -notcontains $_.Name -and $files.Count -gt 0 -and @($files | Where-Object { $_.Extension -ne ".mui" }).Count -eq 0
} | Remove-Item -Recurse -Force

# 许可证放在 exe 旁边：本项目 MIT，libmpv LGPL。
Copy-Item LICENSE "$app\LICENSE.txt"
Copy-Item "$libmpv\LICENSE.LGPL" "$app\LICENSE.LGPL"
foreach ($file in "Nkuplay.exe", "Nkuplay.pri", "App.xbf", "nkuplay_ffi.dll", "libmpv-2.dll") {
    if (-not (Test-Path "$app\$file")) { throw "发布结果里少了 $file" }
}

# 压缩包里套一层 Nkuplay 文件夹，解压出来不会散一地。
$zip = "$out\Nkuplay-$version-win-x64.zip"
Compress-Archive -Path $app -DestinationPath $zip
Write-Output "压缩包 -> $zip"

if ($SkipSetup) { return }

if (-not $Iscc) {
    $Iscc = @(
        "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) { throw "没有 Inno Setup 7 的 ISCC.exe：装上 Inno Setup 7，或用 -Iscc 指定" }

Invoke-Checked $Iscc /Q "/DAppVersion=$version" "/DSourceDir=$root\$app" "/O$root\$out" installer\Nkuplay.iss
Write-Output "安装包 -> $out\Nkuplay-$version-win-x64-setup.exe"
