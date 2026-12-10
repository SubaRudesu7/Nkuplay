//! Nkuplay 的播放内核：libmpv。
//!
//! [`start`] 在运行时加载 `libmpv-2.dll`，在自己的线程上开一个 mpv 实例。界面用 [`attach`]
//! 把画面要画进的表面（XAML 的 `SwapChainPanel`，或一个窗口）交给它，每次屏幕刷新调用 [`frame`]；
//! 播放用 [`load`]、[`play`]、[`pause`]、[`seek`] 这些函数，播放器的状态由 [`observe`] 给的回调收。
//! 没有启动成功时这些函数什么也不做。
//!
//! 弹幕也由内核画：[`set_danmaku`] 交给它一集的弹幕，它每次屏幕刷新按播放位置算出屏上的弹幕，
//! 用 mpv 的 `osd-overlay` 画在画面上（排版见 `nkuplay-danmaku`）。
//!
//! Windows 用 Direct3D 11 画（`d3d`），Android 用 OpenGL ES 经 EGL 画（`gles`）；
//! 其他平台上这些函数都什么也不做。

#[cfg(target_os = "android")]
mod android;
#[cfg(windows)]
mod d3d;
#[cfg(target_os = "android")]
mod gles;
#[cfg(kernel)]
mod kernel;
#[cfg(kernel)]
mod sys;
mod url;

#[cfg(target_os = "android")]
pub use android::{set_files_dir, set_java_vm};

pub use nkuplay_danmaku::{
    Comment as DanmakuComment, Config as DanmakuConfig, FONTS as DANMAKU_FONTS, Mode as DanmakuMode,
};

/// 画面画进哪里。
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Surface {
    /// XAML（WinUI 3 或系统 XAML）`SwapChainPanel` 的 `ISwapChainPanelNative` 指针。
    SwapChainPanel(u64),
    /// 一个 Win32 窗口（`HWND`），画面铺满它的客户区。
    Window(isize),
    /// Android 的 Surface（`ANativeWindow*`，加过一次引用：内核放开它时释放）。
    AndroidWindow(usize),
}

/// 播放器在做什么。
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Phase {
    /// 没有打开视频。
    Idle,
    Loading,
    Playing,
    Paused,
    /// 在等缓存。
    Buffering,
    /// 播到了最后，停在最后一帧。
    Ended,
    /// 没能打开或播放，原因在 [`Observation::error`] 里。
    Failed,
}

/// 播放器某一刻的状态。内核只在它变了时交出来（最多每 100 毫秒一次）。
#[derive(Clone, Debug, PartialEq)]
pub struct Observation {
    pub phase: Phase,
    pub position_ms: i64,
    /// 不知道时为空。
    pub duration_ms: Option<i64>,
    pub seekable: bool,
    /// 0 到 1。
    pub volume: f64,
    pub muted: bool,
    pub error: Option<String>,
}

/// 启动内核：加载 libmpv，等 mpv 和它的 Direct3D 渲染器就绪。已经启动过则什么也不做；
/// 不成功时说明原因（例如找不到 `libmpv-2.dll`），以后可以再试。
pub fn start() -> Result<(), String> {
    #[cfg(kernel)]
    {
        kernel::start()
    }
    #[cfg(not(kernel))]
    {
        Err("libmpv is only wired up on Windows so far".into())
    }
}

/// 正在用的 mpv 的版本，例如 `v0.42.0`；没有启动时为空。
pub fn version() -> Option<String> {
    #[cfg(kernel)]
    {
        kernel::get().map(|kernel| kernel.version().to_string())
    }
    #[cfg(not(kernel))]
    {
        None
    }
}

/// 以后播放器的状态变了就交给 `observer`（在内核线程上调用，不要在里面做慢的事）。
/// 换一个就不再交给旧的。
pub fn observe(observer: impl Fn(Observation) + Send + 'static) {
    #[cfg(kernel)]
    if let Some(kernel) = kernel::get() {
        kernel.observe(Some(Box::new(observer)));
    }
    #[cfg(not(kernel))]
    let _ = observer;
}

#[cfg(kernel)]
fn execute(op: kernel::Op) {
    if let Some(kernel) = kernel::get() {
        kernel.execute(op);
    }
}

/// 打开 `url`（`file://` 或网址）并开始播放，替换正在播的。[`start_at`] 指定过这个地址时从那里开始。
pub fn load(url: &str) {
    #[cfg(kernel)]
    execute(kernel::Op::Load(url.to_string()));
    #[cfg(not(kernel))]
    let _ = url;
}

/// 停止播放，关掉文件。
pub fn unload() {
    #[cfg(kernel)]
    execute(kernel::Op::Unload);
}

/// 接着播；播到最后了就从头播。
pub fn play() {
    #[cfg(kernel)]
    execute(kernel::Op::Play);
}

pub fn pause() {
    #[cfg(kernel)]
    execute(kernel::Op::Pause);
}

/// 跳到第 `position_ms` 毫秒。
pub fn seek(position_ms: i64) {
    #[cfg(kernel)]
    execute(kernel::Op::Seek(position_ms));
    #[cfg(not(kernel))]
    let _ = position_ms;
}

/// 音量，0 到 1。
pub fn set_volume(volume: f64) {
    #[cfg(kernel)]
    execute(kernel::Op::SetVolume(volume));
    #[cfg(not(kernel))]
    let _ = volume;
}

pub fn set_muted(muted: bool) {
    #[cfg(kernel)]
    execute(kernel::Op::SetMuted(muted));
    #[cfg(not(kernel))]
    let _ = muted;
}

/// 以后画面画进 `target`，`width` × `height` 是它的像素尺寸，`scale` 是显示缩放（像素 / DIP，
/// 100% 时为 1）；挂上新的就放开旧的。XAML 面板要在它的界面线程上挂：交换链在这里设给面板。
pub fn attach(target: Surface, width: u32, height: u32, scale: f64) {
    #[cfg(kernel)]
    if let Some(kernel) = kernel::get() {
        kernel.attach(target, width, height, scale);
    }
    #[cfg(not(kernel))]
    let _ = (target, width, height, scale);
}

/// 表面的像素尺寸或显示缩放变了。
pub fn resize(width: u32, height: u32, scale: f64) {
    #[cfg(kernel)]
    if let Some(kernel) = kernel::get() {
        kernel.resize(width, height, scale);
    }
    #[cfg(not(kernel))]
    let _ = (width, height, scale);
}

/// 放开表面；内核丢掉交换链以后才返回，之后界面就可以释放表面了。
pub fn detach() {
    #[cfg(kernel)]
    if let Some(kernel) = kernel::get() {
        kernel.detach();
    }
}

/// 屏幕要刷新了（XAML 的 `CompositionTarget.Rendering` 等帧时钟每帧调一次）：
/// 内核按播放位置更新弹幕，有新画面就画。
pub fn frame() {
    #[cfg(kernel)]
    if let Some(kernel) = kernel::get() {
        kernel.frame();
    }
}

/// 应用退出时调用：停下播放，把 mpv 整个关掉，最多等 3 秒。
pub fn shutdown() {
    #[cfg(kernel)]
    if let Some(kernel) = kernel::get() {
        kernel.shutdown();
    }
}

/// 正在播放的视频的章节和编码信息；没有打开视频时都为空。
#[derive(Clone, Debug, Default, PartialEq)]
pub struct MediaInfo {
    /// 每一章从第几秒开始、叫什么，按时间排。
    pub chapters: Vec<(f64, String)>,
    pub video_codec: Option<String>,
    pub width: u32,
    pub height: u32,
    pub fps: Option<f64>,
    /// 比特每秒。
    pub video_bitrate: Option<f64>,
    pub pixel_format: Option<String>,
    pub color_matrix: Option<String>,
    /// 传递函数，例如 `bt.1886`、`pq`。
    pub gamma: Option<String>,
    /// 正在用的硬件解码，例如 `d3d11va`；软件解码时为空。
    pub decoder: Option<String>,
    pub audio_codec: Option<String>,
    pub channels: Option<u32>,
    pub sample_rate: Option<u32>,
    pub audio_bitrate: Option<f64>,
    pub subtitle_codec: Option<String>,
    pub subtitle_language: Option<String>,
    /// 视频里的字幕轨和导入的字幕文件，按 mpv 的顺序。
    pub subtitles: Vec<SubtitleTrack>,
    pub file_format: Option<String>,
    /// 字节。
    pub file_size: Option<u64>,
    pub dropped_frames: u64,
}

/// 一条字幕轨。
#[derive(Clone, Debug, Default, PartialEq)]
pub struct SubtitleTrack {
    /// mpv 的轨道编号（`sid`）。
    pub id: i64,
    pub title: Option<String>,
    /// 语言代码，例如 `chi`、`eng`。
    pub language: Option<String>,
    /// 正在显示的那一条。
    pub selected: bool,
    /// 用户导入的字幕文件。
    pub external: bool,
}

/// 显示第 `id` 条字幕轨；`None` 时不显示字幕。没有内核时什么也不做。
pub fn select_subtitle(id: Option<i64>) {
    match id {
        Some(id) => set_property("sid", &id.to_string()),
        None => set_property("sid", "no"),
    }
}

/// 一个地址交给 mpv 时的写法：本机文件是路径，其他照原样。
pub fn location(url: &str) -> String {
    url::to_mpv_location(url)
}

/// 换弹幕的显示方式：当前这一集按新的设置重新排。没有装上 libmpv 内核时什么也不做。
pub fn set_danmaku_config(config: DanmakuConfig) {
    #[cfg(kernel)]
    kernel::set_danmaku_config(config);
    #[cfg(not(kernel))]
    let _ = config;
}

/// 执行一条 mpv 命令，例如 `["sub-add", 文件, "select"]`、`["cycle", "audio"]`。
/// 没有内核时什么也不做。
pub fn command(words: &[&str]) {
    #[cfg(kernel)]
    kernel::command(words);
    #[cfg(not(kernel))]
    let _ = words;
}

/// 设一个 mpv 属性，值按字符串写，例如 `("speed", "1.5")`。没有内核时什么也不做。
pub fn set_property(name: &str, value: &str) {
    #[cfg(kernel)]
    kernel::set_property(name, value);
    #[cfg(not(kernel))]
    let _ = (name, value);
}

/// 读出正在播放的视频的章节和编码信息，从交回的通道回话；没有内核时为空。
pub fn media_info() -> Option<std::sync::mpsc::Receiver<MediaInfo>> {
    #[cfg(kernel)]
    {
        kernel::media_info()
    }
    #[cfg(not(kernel))]
    {
        None
    }
}

/// 交给内核一集的弹幕，替换之前的；`shift` 是弹弹play 给的时间偏移（秒）。
/// 排版在内核线程上做。没有装上 libmpv 内核时什么也不做。
pub fn set_danmaku(comments: Vec<DanmakuComment>, shift: f64) {
    #[cfg(kernel)]
    kernel::set_danmaku(Some((comments, shift)));
    #[cfg(not(kernel))]
    let _ = (comments, shift);
}

/// 去掉弹幕：关闭视频或换片时调用。
pub fn clear_danmaku() {
    #[cfg(kernel)]
    kernel::set_danmaku(None);
}

/// 显示或隐藏弹幕；隐藏时弹幕仍留在内核里，再显示时接着画。
pub fn show_danmaku(visible: bool) {
    #[cfg(kernel)]
    kernel::show_danmaku(visible);
    #[cfg(not(kernel))]
    let _ = visible;
}

/// 断点续播：下一次打开 `url` 时从 `position_ms` 毫秒处开始播。只对紧接着的那次打开有效，
/// 打开的是别的地址就作废。要在 [`load`] 之前调用。没有装上 libmpv 内核时什么也不做。
pub fn start_at(url: &str, position_ms: i64) {
    #[cfg(kernel)]
    kernel::start_at(Some((url.to_string(), position_ms)));
    #[cfg(not(kernel))]
    let _ = (url, position_ms);
}

/// 把正在播放的这一帧画面（不含字幕和弹幕）存成 JPEG 图片 `path`。请求马上排进内核的队列，
/// 所以在 [`load`] 下一个视频之前调用，存的就是现在这个视频的画面。存好了（为真）或没能存
/// （为假，比如没在播放）从交回的通道回话；没有装上 libmpv 内核时为空。
pub fn snapshot(path: std::path::PathBuf) -> Option<std::sync::mpsc::Receiver<bool>> {
    #[cfg(kernel)]
    {
        kernel::snapshot(path)
    }
    #[cfg(not(kernel))]
    {
        let _ = path;
        None
    }
}

/// 不再指定下一次打开时从哪里开始。
pub fn no_start() {
    #[cfg(kernel)]
    kernel::start_at(None);
}
