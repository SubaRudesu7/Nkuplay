<div align="center">

# Nkuplay

**一个提供找番下番看番一体化体验的视频播放器**

多平台原生界面 · 弹幕系统 · Bangumi 同步

</div>

---

## 功能

**媒体库**
- 添加文件夹后自动把同一部番的剧集归到一起，从弹弹play 取回正式名称和海报。
- 番剧详情页：简介、标签、评分、评论、制作信息，正片 / 特别篇 / OP·ED。

**弹幕**
- 弹弹play自动识别匹配弹幕，支持手动识别。
- 滚动、顶部、底部弹幕，可调样式、显示区域、速度、屏蔽词。

**Bangumi同步与番剧**
- 支持Bangumi账号登录后观看记录同步。
- 新番时间表提供当季新番放送时间。

**番剧下载** <img src="https://img.shields.io/badge/%E5%BC%80%E5%8F%91%E4%B8%AD-f59e0b?style=flat-square" alt="开发中" align="absmiddle">

**番剧商店** <img src="https://img.shields.io/badge/%E5%BC%80%E5%8F%91%E4%B8%AD-f59e0b?style=flat-square" alt="开发中" align="absmiddle">

## 开发计划

- [ ] 番剧下载
- [ ] 番剧商店
- [ ] 支持 Anime4K 超分
- [x] Android 版
- [ ] iOS 版

## 安装

到 [Releases](https://github.com/SubaRudesu7/Nkuplay/releases/latest) 下载：

**Windows**

- **安装包** `Nkuplay-<版本>-win-x64-setup.exe`：装到 `%LOCALAPPDATA%\Programs\Nkuplay`，不需要管理员权限。
- **便携版** `Nkuplay-<版本>-win-x64.zip`：解压后运行 `Nkuplay\Nkuplay.exe`。

不需要另外安装 .NET。系统要求：Windows 10 2004（19041）或更高版本，64 位。

**Android**

- `Nkuplay-<版本>-android-arm64.apk`：下载到手机上直接安装。

系统要求：Android 12 或更高版本，arm64。

## 从源码构建

### Windows

需要：

- [Rust](https://rustup.rs/)（版本由 `rust-toolchain.toml` 固定，rustup 会自动安装）
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [uniffi-bindgen-cs](https://github.com/NordSecurity/uniffi-bindgen-cs) `v0.12.0+v0.32.0`：

  ```powershell
  cargo install uniffi-bindgen-cs --git https://github.com/NordSecurity/uniffi-bindgen-cs --tag v0.12.0+v0.32.0 --locked
  ```

- libmpv：下载 mpv 官方的 `libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip`，解压到 `third_party/libmpv/`。

构建并运行：

```powershell
dotnet build apps\windows\Nkuplay\Nkuplay.csproj -c Release -p:Platform=x64
```

```powershell
target\windows\Release\Nkuplay.exe
```

构建时会先编译 Rust 引擎、生成 C# 绑定，再编译界面。

### Android

需要：

- [Rust](https://rustup.rs/) 和 Android 的编译目标：

  ```powershell
  rustup target add aarch64-linux-android x86_64-linux-android
  ```

- [cargo-ndk](https://github.com/bbqsrc/cargo-ndk) `4.1.2`：

  ```powershell
  cargo install cargo-ndk --version 4.1.2 --locked
  ```

- Android SDK，以及 NDK `29.0.14206865`
- JDK 21

在 `apps\android` 下构建：

```powershell
.\gradlew.bat :app:assembleDebug
```

构建时会先用 cargo-ndk 编译 Rust 引擎、生成 Kotlin 绑定、下载 [media-kit](https://github.com/media-kit/libmpv-android-video-build) 编好的 libmpv，再编译界面。APK 在 `apps\android\app\build\outputs\apk\debug\`。

### 接口凭证和测试

**可选的接口凭证**（构建时从环境变量读取，没有也能构建，对应功能关闭）：

| 环境变量 | 用途 |
|---|---|
| `DANDANPLAY_APP_ID`、`DANDANPLAY_APP_SECRET` | 弹弹play：识别剧集、弹幕、番剧资料 |
| `BANGUMI_APP_ID`、`BANGUMI_APP_SECRET` | Windows 版的 Bangumi 浏览器授权登录（令牌登录不需要） |
| `BANGUMI_ANDROID_APP_ID`、`BANGUMI_ANDROID_APP_SECRET` | Android 版的 Bangumi 浏览器授权登录（另注册的应用，回调 `nkuplay://callback`） |
| `NKUPLAY_TMDB_KEY` | TMDB 剧照 |

测试：

```powershell
cargo test --workspace
```

### 项目结构

Rust 写的引擎通过 [UniFFI](https://github.com/mozilla/uniffi-rs) 导出给各平台的原生界面，目前有 Windows（WinUI 3 + C#）和 Android（Kotlin + Jetpack Compose）。

| 位置 | 内容 |
|---|---|
| `crates/nkuplay-protocol` | 界面能看到的状态和能发的命令 |
| `crates/nkuplay-core` | 引擎：业务逻辑、媒体库、进度、设置、同步 |
| `crates/nkuplay-mpv` | libmpv 播放内核 |
| `crates/nkuplay-danmaku` | 弹幕排版 |
| `crates/nkuplay-dandanplay` | 弹弹play 客户端 |
| `crates/nkuplay-bangumi` | Bangumi 客户端 |
| `crates/nkuplay-net` | 网络请求（设置里的代理端口，默认直连）和网络诊断 |
| `crates/nkuplay-ffi` | 给各平台界面的接口 |
| `crates/nkuplay-bindgen` | 生成 Kotlin 绑定（C# 的用 uniffi-bindgen-cs） |
| `apps/windows` | Windows 界面 |
| `apps/android` | Android 界面 |

## 致谢

- [mpv](https://mpv.io/)：播放内核（libmpv，LGPL）
- [media-kit](https://github.com/media-kit/libmpv-android-video-build)：Android 版用的 libmpv（LGPL）
- [弹弹play](https://www.dandanplay.com/)：剧集识别、弹幕和番剧资料
- [Bangumi 番组计划](https://bgm.tv/)：观看记录同步
- [bangumi-data](https://github.com/bangumi-data/bangumi-data)：播出时间（CC BY 4.0）
- [TMDB](https://www.themoviedb.org/)：剧照。This product uses the TMDB API but is not endorsed or certified by TMDB.

## 许可证

[MIT](LICENSE)

随附的 libmpv 以 LGPL 发布，许可证全文见发布包中的 `LICENSE.LGPL`。
