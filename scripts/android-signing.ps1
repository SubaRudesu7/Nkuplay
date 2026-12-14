# 生成安卓的正式签名密钥，并准备好本地构建和发版要用的东西。只需要跑一次：
#   1. 用 JDK 的 keytool 生成 PKCS12 密钥库（RSA 4096，别名 nkuplay），密码随机生成，不显示出来；
#   2. 设成用户级环境变量：NKUPLAY_KEYSTORE、NKUPLAY_KEYSTORE_PASSWORD、NKUPLAY_KEY_ALIAS（本地编 release 包用）；
#   3. 把发版工作流要的 secret 加进 GitHub 仓库：ANDROID_KEYSTORE_BASE64、ANDROID_KEYSTORE_PASSWORD，
#      还有用户级环境变量里已有的 BANGUMI_ANDROID_APP_ID、BANGUMI_ANDROID_APP_SECRET。
# 密钥库丢了以后的版本就没法覆盖安装已经发出去的版本：跑完把密钥库文件和密码另外备份好。
#
# 用法：powershell -File scripts\android-signing.ps1 [-Keystore 路径] [-Proxy 主机:端口]
# 已经有密钥库时不重新生成，只补环境变量和 secret。

param(
    # 密钥库放在仓库外面。默认放在 Android SDK 旁边的 keys 文件夹。
    [string]$Keystore = (Join-Path (Split-Path $env:ANDROID_HOME -Parent) "keys\nkuplay-release.jks"),
    [string]$Alias = "nkuplay",
    # 连 GitHub 用的代理；填空字符串表示直连。
    [string]$Proxy = "127.0.0.1:7897",
    [string]$Repo = "SubaRudesu7/Nkuplay"
)

$ErrorActionPreference = "Stop"

function Get-UserVariable([string]$Name) {
    [Environment]::GetEnvironmentVariable($Name, "User")
}

function Set-UserVariable([string]$Name, [string]$Value) {
    [Environment]::SetEnvironmentVariable($Name, $Value, "User")
    Set-Item "env:$Name" $Value
}

# 随机密码：32 个字母和数字。
function New-Password {
    $chars = [char[]]"ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789"
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
}

$keytool = Join-Path $env:JAVA_HOME "bin\keytool.exe"
if (-not (Test-Path $keytool)) { throw "找不到 keytool：$keytool（JAVA_HOME 设好了吗）" }
$gh = "C:\Program Files\GitHub CLI\gh.exe"
if (-not (Test-Path $gh)) { throw "找不到 GitHub CLI：$gh" }

# ——1. 密钥库——
if (Test-Path $Keystore) {
    $password = Get-UserVariable "NKUPLAY_KEYSTORE_PASSWORD"
    if (-not $password) { throw "已经有密钥库 $Keystore，但用户级环境变量里没有它的密码 NKUPLAY_KEYSTORE_PASSWORD" }
    Write-Host "已经有密钥库：$Keystore，不重新生成。"
} else {
    New-Item -ItemType Directory -Force (Split-Path $Keystore -Parent) | Out-Null
    $password = New-Password
    & $keytool -genkeypair -storetype PKCS12 -keystore $Keystore -alias $Alias -keyalg RSA -keysize 4096 `
        -validity 10000 -dname "CN=Nkuplay" -storepass $password -keypass $password | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "keytool 没能生成密钥库" }
    Write-Host "生成了密钥库：$Keystore"
}

# ——2. 本地环境变量——
Set-UserVariable "NKUPLAY_KEYSTORE" $Keystore
Set-UserVariable "NKUPLAY_KEYSTORE_PASSWORD" $password
Set-UserVariable "NKUPLAY_KEY_ALIAS" $Alias
Write-Host "设好了用户级环境变量 NKUPLAY_KEYSTORE、NKUPLAY_KEYSTORE_PASSWORD、NKUPLAY_KEY_ALIAS（新开的终端才看得到）。"

# ——3. 仓库的 secret——
if ($Proxy) { $env:HTTPS_PROXY = "http://$Proxy" }
$secrets = [ordered]@{
    ANDROID_KEYSTORE_BASE64   = [Convert]::ToBase64String([IO.File]::ReadAllBytes($Keystore))
    ANDROID_KEYSTORE_PASSWORD = $password
    BANGUMI_ANDROID_APP_ID    = Get-UserVariable "BANGUMI_ANDROID_APP_ID"
    BANGUMI_ANDROID_APP_SECRET = Get-UserVariable "BANGUMI_ANDROID_APP_SECRET"
}
foreach ($name in $secrets.Keys) {
    $value = $secrets[$name]
    if (-not $value) {
        Write-Host "跳过 $name：用户级环境变量里没有。"
        continue
    }
    & $gh secret set $name --repo $Repo --body $value
    if ($LASTEXITCODE -ne 0) { throw "没能设 secret $name" }
    Write-Host "设好了仓库 secret $name"
}

Write-Host ""
Write-Host "完成。记得把密钥库文件和密码另外备份（密码在用户级环境变量 NKUPLAY_KEYSTORE_PASSWORD 里）。"
