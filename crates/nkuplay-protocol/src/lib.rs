//! Nkuplay 的协议：界面显示的状态，改变它的命令，以及引擎要界面替它做的事。
//! 都是普通的 Rust 类型，能序列化成 JSON；各平台的界面通过 `nkuplay-ffi` 用它们。

mod source;

pub use source::{MediaSource, SourceFile, file_path, file_url};

use serde::{Deserialize, Serialize};

// 打开 `ffi` 时，这些类型经 UniFFI 导出给各平台的界面（见 `nkuplay-ffi`）。
#[cfg(feature = "ffi")]
uniffi::setup_scaffolding!();

/// 命令失败的原因：一个给程序看的代码（例如 `invalid_volume`）和一句给人看的话。
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct CommandError {
    pub code: String,
    pub message: String,
}

impl CommandError {
    pub fn new(code: impl Into<String>, message: impl Into<String>) -> Self {
        Self {
            code: code.into(),
            message: message.into(),
        }
    }
}

impl std::fmt::Display for CommandError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "{}: {}", self.code, self.message)
    }
}

impl std::error::Error for CommandError {}

/// 界面文字的语言。选项的名字（[`Appearance::label`] 等）按它给出。
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Enum))]
pub enum Lang {
    En,
    ZhHans,
}

/// 引擎要界面替它做的事：引擎自己做不了，要靠平台。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Enum))]
pub enum Effect {
    /// 用浏览器打开这个 https 地址（安卓用 Custom Tabs）。
    OpenUrl { url: String },
    /// 在系统的文件管理器里打开这个文件夹。安卓不支持，不理。
    RevealFolder { path: String },
    /// 窗口进入（`on` 为真）或退出全屏：打开视频时按“自动全屏”进入，离开播放页时退出。
    /// 已经是这样了就不用管。安卓的播放页本来就是横屏沉浸，不理。
    Fullscreen { on: bool },
}

/// 播放器在做什么。
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Enum))]
pub enum PlayPhase {
    /// 没有打开视频。
    Idle,
    Loading,
    Playing,
    Paused,
    /// 在等缓存。
    Buffering,
    /// 播到了最后，停在最后一帧。
    Ended,
    /// 没能打开或播放。
    Failed,
}

/// 播放器此刻的状态：位置变得快，所以和 [`State`] 分开交给界面（最多每 100 毫秒一次）。
/// 两次之间界面按 `phase` 和倍速自己往前推，进度条才走得平滑。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Playback {
    pub phase: PlayPhase,
    pub position_ms: i64,
    /// 不知道时为空。
    pub duration_ms: Option<i64>,
    pub seekable: bool,
}

impl Playback {
    /// 没有打开视频时。
    pub fn idle() -> Self {
        Self {
            phase: PlayPhase::Idle,
            position_ms: 0,
            duration_ms: None,
            seekable: false,
        }
    }

    /// 在播，或者在等缓存（缓存好了接着播）。
    pub fn playing(&self) -> bool {
        matches!(self.phase, PlayPhase::Playing | PlayPhase::Buffering)
    }
}

/// 引擎：持有状态，执行命令。
pub trait Engine: Commands {
    fn state(&self) -> &State;
    /// 收下后台做完的事。后台任务完成时，宿主在引擎所在的线程上调用它。
    fn wake(&mut self);
    /// 取走还没交给界面的 [`Effect`]。
    fn take_effects(&mut self) -> Vec<Effect>;
}

/// 定义一个“几选一”的枚举，每个选项带英文和简体中文的名字。名字经 UniFFI 导出，
/// 各平台的界面都用它（C# 是扩展方法 `Label(lang)`，Kotlin 是方法 `label(lang)`）。
macro_rules! choice {
    (
        $(#[$meta:meta])*
        pub enum $name:ident {
            $(
                $(#[$variant_meta:meta])*
                $variant:ident => ($en:literal, $zh:literal),
            )*
        }
    ) => {
        $(#[$meta])*
        #[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, Serialize, Deserialize)]
        #[cfg_attr(feature = "ffi", derive(uniffi::Enum))]
        pub enum $name {
            $(
                $(#[$variant_meta])*
                $variant,
            )*
        }

        impl $name {
            /// 全部选项，按声明的顺序。
            pub const ALL: &'static [Self] = &[$(Self::$variant),*];
        }

        #[cfg_attr(feature = "ffi", uniffi::export)]
        impl $name {
            /// 给用户看的名字。
            pub fn label(&self, lang: Lang) -> String {
                match self {
                    $(Self::$variant => match lang {
                        Lang::En => $en,
                        Lang::ZhHans => $zh,
                    },)*
                }
                .to_string()
            }
        }
    };
}

/// 由同一份清单定义命令的 trait（引擎实现它）和枚举（跨语言、JSON 用它）。
macro_rules! commands {
    (
        $(
            $(#[$meta:meta])*
            $variant:ident => fn $name:ident($($arg:ident: $ty:ty),* $(,)?);
        )*
    ) => {
        /// 改变状态的命令。
        pub trait Commands {
            $(
                $(#[$meta])*
                fn $name(&mut self, $($arg: $ty),*) -> Result<(), CommandError>;
            )*
        }

        /// 一条命令，字段和 [`Commands`] 里同名方法的参数一样。
        #[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
        #[serde(tag = "command", rename_all = "snake_case")]
        #[cfg_attr(feature = "ffi", derive(uniffi::Enum))]
        pub enum Command {
            $(
                $(#[$meta])*
                $variant { $($arg: $ty),* },
            )*
        }

        impl Command {
            /// 在 `engine` 上执行这条命令。
            pub fn apply(self, engine: &mut (impl Commands + ?Sized)) -> Result<(), CommandError> {
                match self {
                    $(Self::$variant { $($arg),* } => engine.$name($($arg),*),)*
                }
            }
        }
    };
}

choice! {
    /// 当前视频的弹幕处于什么阶段。
    pub enum DanmakuStatus {
        /// 没有打开视频。
        Off => ("Off", "未开启"),
        /// 这个构建没有弹弹play 的凭证，弹幕功能不可用。
        Unavailable => ("Not configured", "未配置"),
        /// 正在识别文件并获取弹幕。
        Matching => ("Looking up…", "正在识别…"),
        /// 已识别出是哪一集，弹幕已取回。
        Loaded => ("Loaded", "已加载"),
        /// 弹弹play 认不出这个文件。
        NoMatch => ("No match", "未识别"),
        /// 识别或获取弹幕时出错，原因在 `danmaku_error` 里。
        Failed => ("Failed", "获取失败"),
    }
}

choice! {
    /// 一周中的一天，用来按更新日筛选新番。
    pub enum Weekday {
        Monday => ("Mon", "周一"),
        Tuesday => ("Tue", "周二"),
        Wednesday => ("Wed", "周三"),
        Thursday => ("Thu", "周四"),
        Friday => ("Fri", "周五"),
        Saturday => ("Sat", "周六"),
        Sunday => ("Sun", "周日"),
    }
}

#[cfg_attr(feature = "ffi", uniffi::export)]
impl Weekday {
    /// 日期后面的全称：“星期五”。
    pub fn long_label(&self, lang: Lang) -> String {
        let (en, zh) = match self {
            Self::Monday => ("Monday", "星期一"),
            Self::Tuesday => ("Tuesday", "星期二"),
            Self::Wednesday => ("Wednesday", "星期三"),
            Self::Thursday => ("Thursday", "星期四"),
            Self::Friday => ("Friday", "星期五"),
            Self::Saturday => ("Saturday", "星期六"),
            Self::Sunday => ("Sunday", "星期日"),
        };
        match lang {
            Lang::En => en,
            Lang::ZhHans => zh,
        }
        .to_string()
    }
}

choice! {
    /// 本季新番列表处于什么阶段。列表来自弹弹play，存在硬盘上：
    /// 第一次打开首页时取一次，之后只读缓存，用户点“刷新”才重新取。
    pub enum ShinStatus {
        /// 首页还没打开过，没有读缓存也没有取。
        NotLoaded => ("Not loaded", "未获取"),
        /// 这个构建没有弹弹play 的凭证，又没有缓存。
        Unavailable => ("Not configured", "未配置"),
        Loading => ("Loading…", "正在获取…"),
        Loaded => ("Loaded", "已获取"),
        /// 获取失败，原因在 `shin_error` 里。
        Failed => ("Failed", "获取失败"),
    }
}

choice! {
    /// 详情页剧集的分组。
    pub enum DetailGroup {
        Main => ("Episodes", "正片"),
        Special => ("Specials", "特别篇"),
        Extra => ("OP / ED", "OP / ED"),
    }
}

/// 继续播放里的一部番（最近看的那一集），或没认出的一个视频。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Recent {
    pub id: i64,
    /// 作品名；弹弹play 认出之前是文件名。
    pub title: String,
    /// 剧集名；没认出时为空。
    pub episode: String,
    pub source: MediaSource,
    /// 作品的海报（弹弹play 认出后才有）；`has_poster` 为假时没有意义。
    pub poster: MediaSource,
    pub has_poster: bool,
    /// 卡片上的画面：上次离开时的，全黑时换成这一集的剧照；`has_shot` 为假时没有意义。
    pub shot: MediaSource,
    pub has_shot: bool,
    /// 看了百分之几。
    pub percent: i64,
    /// 卡片上的进度条画多长，0 到 1；刚开始看的也露出一点。
    pub bar: f64,
    /// 剧集名里的“第N话”；没有时为空。
    pub part: String,
    /// 作品类别，例如“TV动画”；不知道时为空。
    pub kind: String,
    /// 弹弹play 的作品编号，有详情页；没认出时为 0。
    pub anime_id: i64,
    /// 首页大图；`has_backdrop` 为假时没有意义。
    pub backdrop: MediaSource,
    pub has_backdrop: bool,
    /// 大图是剧照或离开时的画面（清晰显示）；否则是海报（虚化显示）。
    pub sharp: bool,
    /// 上次看的时候：“今天 20:00”“昨天 00:27”“11月24日”（不是今年的带年份）；没记下时为空。
    pub when: String,
    /// 这一集看完了。
    pub finished: bool,
}

/// 首页推荐的一部本季新番：大卡轮播的，或右边小卡空着时放的（卡上不写推荐理由）。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct HomeShow {
    /// 大卡里是翻页点的编号，小卡里是第几张，都从 1 起。
    pub id: i64,
    /// 弹弹play 的作品编号（点开用 `OpenAnime`）。
    pub anime_id: i64,
    pub title: String,
    /// 卡底：这部番的一张 TMDB 剧照（横图）；`has_still` 为假时没有剧照，界面用海报代替。
    pub still: MediaSource,
    pub has_still: bool,
    pub poster: MediaSource,
    pub has_poster: bool,
    /// 开播日期，例如“2026年7月3日”；不知道时为空。
    pub premiere: String,
    /// 一共几话；不知道时为 0。
    pub episode_count: i64,
    /// 作品类别，例如“TV动画”；不知道时为空。
    pub kind: String,
    /// 简介；不知道时为空。
    pub summary: String,
}

/// 首页大图下面的一个翻页点。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct HeroDot {
    pub id: i64,
    /// 正在显示这一张。
    pub on: bool,
}

/// 首页上一个看不见的记号，用来知道滚到了哪里。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct HomeMark {
    /// 从 100 起。滚动位置按各项的编号报告，所以和首页别的列表（大图、翻页点是 1 起，
    /// 星期是 201 起）错开。
    pub id: i64,
    /// 到下一个记号有多高。
    pub height: f64,
}

choice! {
    /// 设置 · 网络里诊断卡的标题：按出口 IP 的国家写网络在哪。
    pub enum NetPlace {
        /// 还没测过，或查不到国家。
        Unknown => ("Network", "网络"),
        Domestic => ("Domestic network", "国内网络"),
        Abroad => ("Overseas network", "海外网络"),
    }
}

choice! {
    /// 一个服务按现在的网络设置连不连得上。
    pub enum NetStatus {
        Checking => ("Checking", "检测中"),
        Ok => ("Available", "可用"),
        Down => ("Unavailable", "不可用"),
    }
}

/// 诊断卡上的一行：一个服务连不连得上。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct NetService {
    pub id: i64,
    /// “弹弹play”“TMDB”“Bangumi”“放送时间”。
    pub name: String,
    pub status: NetStatus,
}

/// 设置 · 网络的诊断：按现在的设置（填了代理端口走代理，没填直连）测各服务连不连得上。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Network {
    pub place: NetPlace,
    pub services: Vec<NetService>,
    /// 正在测。
    pub checking: bool,
    /// 测过至少一次。
    pub checked: bool,
}

/// 本季新番上面的一个星期按钮。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DayChip {
    pub id: i64,
    pub day: Weekday,
    /// 正在看这一天。
    pub on: bool,
}

/// 本季新番里的一部作品。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct ShinAnime {
    /// 弹弹play 的作品编号。
    pub id: i64,
    pub title: String,
    /// 海报地址；`has_poster` 为假时没有意义。
    pub poster: MediaSource,
    pub has_poster: bool,
    /// 播出时间（北京时间，例如“22:30”）；不知道时为空。
    pub time: String,
}

/// 新番时间表上的一行：一部番在那一天播的那一集。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct ScheduleRow {
    /// 弹弹play 的作品编号。
    pub id: i64,
    pub title: String,
    pub poster: MediaSource,
    pub has_poster: bool,
    /// 播出时间（北京时间，例如“22:30”）。
    pub time: String,
    /// 第几话；还没开播时为 0。
    pub episode: i64,
    /// 已经播了。
    pub aired: bool,
    /// 还有几分钟播；播了的为 -1。
    pub minutes_left: i64,
    /// 这一天里最近要播的那一档（可能有几部同时）。
    pub soon: bool,
}

/// 新番时间表：选中的那一天，和它的后一天。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Schedule {
    /// 选中的是星期几（这一周，周一开始）；默认是今天。
    pub day: Weekday,
    /// 今天是星期几（北京时间）。
    pub today: Weekday,
    /// 周一到周日的按钮，编号从 301 起。
    pub days: Vec<DayChip>,
    /// 选中那天的月和日。
    pub month: i64,
    pub date: i64,
    /// 那天知道时间的番，按时间排。
    pub rows: Vec<ScheduleRow>,
    /// 那天不知道时间的番。
    pub untimed: Vec<ShinAnime>,
    /// 那天一共几部（`rows` 和 `untimed` 加起来）。
    pub count: i64,
    /// 那天还没播的有几部（只算知道时间的）。
    pub upcoming: i64,
    /// 选中的是今天时，“现在”那条线画在第几行前面（`rows` 的下标，可以等于行数）；不是今天时为 -1。
    pub now_at: i64,
    /// 现在几点（北京时间，例如“21:40”）。
    pub now: String,
    /// 选中那天的后一天：是星期几，和那天的番（按时间排，不知道时间的在后面）。
    pub next_day: Weekday,
    pub next: Vec<ShinAnime>,
}

/// 媒体库里的一个文件夹。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Folder {
    pub id: i64,
    pub name: String,
    /// 里面（含子文件夹）的视频文件数。
    pub videos: i64,
    /// 还在扫描这个文件夹。
    pub scanning: bool,
}

/// 媒体库海报墙上的一部番：同一作品在各个文件夹里的剧集合在一起。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Series {
    pub id: i64,
    /// 弹弹play 认出的作品名；没认出时是从文件名里认出的。
    pub title: String,
    /// 海报；`has_poster` 为假时没有意义。
    pub poster: MediaSource,
    pub has_poster: bool,
    /// 有几集。
    pub episodes: i64,
    /// 看过（看完或看了一部分）的最后一集是第几话；都没看过时为 0。
    pub watched_up_to: i64,
    /// 每一集都看完了。
    pub finished: bool,
    /// 看完了几分之几的集，0 到 1：海报底边的进度。
    pub bar: f64,
    /// “继续”要播的那一集是第几话。
    pub resume_number: i64,
}

/// 详情页剧集列表里的一集：弹弹play 的一集（对上了本地文件或没对上），或本地多出来的文件。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DetailEpisode {
    pub id: i64,
    /// 特别篇和 OP/ED 的短编号（`S1`、`C1`）；正片和本地文件为空。
    pub code: String,
    /// 第几集；特别篇和认不出集数的文件为 0。
    pub number: i64,
    /// 剧集标题（不含“第N话”），本地多出来的文件是文件名。
    pub title: String,
    /// 本地有这一集，点了能播放。
    pub local: bool,
    /// 本地文件；`local` 为假时没有意义。
    pub source: MediaSource,
    /// 看了百分之几；没看过为 0。
    pub percent: i64,
    /// 看完了（播到了结尾）。
    pub finished: bool,
    /// “继续”指向这一集。
    pub current: bool,
    /// 缩略图（这一集的第一张剧照）；`has_thumb` 为假时没有意义。
    pub thumb: MediaSource,
    pub has_thumb: bool,
}

/// 详情页这部番里有几个版本（几个字幕组的文件）的一集。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DetailVersions {
    pub id: i64,
    /// 第几集。
    pub number: i64,
    /// 这一集的各个版本，按文件名排。
    pub options: Vec<DetailVersion>,
}

/// 一集的一个版本：一个文件。放哪个版本，这一集以后就用哪个（详情页、继续播放、上一话下一话）。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DetailVersion {
    pub id: i64,
    /// 这个版本的文件：选了它就 `OpenFile` 放它。
    pub source: MediaSource,
    /// 字幕组；文件名里没有时是文件名。
    pub group: String,
    /// 从文件名认出的语言、分辨率、编码、格式，和文件大小：“简体 · MP4 · 182 MB”。
    pub note: String,
    /// 现在用的（上次放的）是这个版本。
    pub chosen: bool,
}

/// 作品的一个标签。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DetailTag {
    pub id: i64,
    pub name: String,
}

/// 一条短评。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DetailComment {
    pub id: i64,
    pub user: String,
    /// 1 到 10；没打分时为 0。
    pub score: i64,
    pub text: String,
}

/// 一个网站的评分，例如“弹弹play”，下面“连载中 9.1”“完结后 6.5”几行。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DetailScoreSite {
    pub id: i64,
    pub site: String,
    pub rows: Vec<DetailScoreRow>,
}

/// 网站下的一项评分：说明（例如“连载中”；只有一项时可能为空）、0 到 10 的分数和写成一位小数的分数。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DetailScoreRow {
    pub id: i64,
    pub label: String,
    pub value: f64,
    pub text: String,
}

/// 制作信息的一条，例如“导演”和“小出卓史”。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DetailFact {
    pub id: i64,
    pub key: String,
    pub value: String,
}

/// 详情页的背景图。换图时编号变，界面借此淡入淡出。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Backdrop {
    pub id: i64,
    pub source: MediaSource,
    /// 是剧照（清晰显示）；否则是海报（虚化显示）。
    pub still: bool,
}

choice! {
    /// 界面跟随系统，或固定浅色、深色。
    pub enum Appearance {
        System => ("System", "跟随系统"),
        Light => ("Light", "浅色"),
        Dark => ("Dark", "深色"),
    }
}

choice! {
    /// 直接压在页面底上的字（海报名和集数、观看历史、时间表的日期，标题栏的 Nkuplay、齿轮和窗口按钮）用什么颜色；
    /// 换了深色或花哨的背景图时用。默认跟着主题（浅色黑字、深色白字）；黑字带一圈淡白光，白字带深色阴影。
    /// 玻璃胶囊里的字不变。
    pub enum FontColor {
        Auto => ("Default", "默认"),
        Black => ("Black", "黑色"),
        White => ("White", "白色"),
    }
}

choice! {
    /// 顶栏能放的页面。
    pub enum Page {
        Home => ("Home", "首页"),
        Library => ("Library", "媒体库"),
        Schedule => ("Schedule", "新番时间表"),
    }
}

choice! {
    /// 一集播完以后做什么。
    pub enum AfterEnd {
        Next => ("Next", "下一话"),
        Loop => ("Loop", "循环"),
        /// 停在最后一帧（默认）。
        Stop => ("Pause", "暂停"),
        Back => ("Back", "返回"),
    }
}

choice! {
    /// 片头片尾（按 mkv 章节认）怎么处理。
    pub enum SkipMode {
        Off => ("Off", "不提示"),
        Button => ("Button", "显示按钮"),
        Auto => ("Auto", "自动跳过"),
    }
}

choice! {
    /// Anime4K 超分的档位。
    pub enum Upscale {
        Off => ("Off", "关闭"),
        Light => ("Light", "轻量"),
        Standard => ("Standard", "标准"),
        High => ("High", "高质量"),
    }
}

choice! {
    /// 画面比例。
    pub enum Aspect {
        Auto => ("Match Video", "跟随视频"),
        Wide => ("16:9", "16:9"),
        Classic => ("4:3", "4:3"),
        Cinema => ("21:9", "21:9"),
        Stretch => ("Stretch", "填满"),
    }
}

choice! {
    /// 画面比例和窗口不一样时怎么摆。
    pub enum Fill {
        Fit => ("Fit", "完整显示"),
        Crop => ("Crop", "裁掉黑边"),
    }
}

choice! {
    /// 弹幕的字体。
    pub enum DanmakuFont {
        YaHei => ("Microsoft YaHei", "微软雅黑"),
        Hei => ("SimHei", "黑体"),
        Deng => ("DengXian", "等线"),
        Song => ("SimSun", "宋体"),
    }
}

choice! {
    /// 设置里的开关。
    pub enum Toggle {
        Resume => ("Resume", "从上次的位置继续"),
        AutoFullscreen => ("Full screen on start", "自动全屏"),
        KeepPitch => ("Keep pitch", "倍速时保持音调"),
        Chapters => ("Chapters", "章节标记"),
        Heat => ("Danmaku heat", "弹幕热度"),
        Preview => ("Hover preview", "悬停预览图"),
        Hwdec => ("Hardware decoding", "硬件解码"),
        Overlap => ("Overlap", "允许重叠"),
        Scroll => ("Scrolling", "滚动"),
        Top => ("Top", "顶部"),
        Bottom => ("Bottom", "底部"),
        Colored => ("Colors", "彩色"),
        Merge => ("Merge repeats", "合并重复"),
    }
}

choice! {
    /// 设置里的数值。
    pub enum Amount {
        Countdown => ("Countdown", "下一话倒计时"),
        SkipSeconds => ("Manual skip", "手动跳过"),
        SeekStep => ("Seek step", "快进快退"),
        HoldSpeed => ("Hold speed", "长按倍速"),
        BarStay => ("Bar stays", "控制栏停留"),
        Cache => ("Cache", "预缓存"),
        Opacity => ("Opacity", "不透明度"),
        Size => ("Size", "字号"),
        Outline => ("Outline", "描边"),
        Area => ("Area", "显示区域"),
        ScrollTime => ("Scroll time", "滚动时间"),
        Gap => ("Line gap", "行距"),
    }
}

choice! {
    /// 能改按键的操作。
    pub enum KeyAction {
        Play => ("Play / Pause", "播放 / 暂停"),
        Rewind => ("Back", "快退"),
        Forward => ("Forward", "快进"),
        Previous => ("Previous", "上一话"),
        Next => ("Next", "下一话"),
        Skip => ("Skip", "跳过"),
        Faster => ("Faster", "加快 0.1"),
        Slower => ("Slower", "减慢 0.1"),
        NormalSpeed => ("Normal speed", "恢复 1 倍"),
        Hold => ("Hold to speed up", "长按快进"),
        Louder => ("Louder", "增大音量"),
        Quieter => ("Quieter", "减小音量"),
        Mute => ("Mute", "静音"),
        Danmaku => ("Danmaku", "显示 / 隐藏弹幕"),
        DanmakuPanel => ("Danmaku panel", "弹幕面板"),
        Subtitle => ("Subtitles", "切换字幕"),
        Audio => ("Audio", "切换音轨"),
        Fullscreen => ("Full screen", "全屏"),
        ExitFullscreen => ("Exit full screen", "退出全屏"),
        Episodes => ("Episodes", "选集"),
        Info => ("Playback info", "播放信息"),
    }
}

choice! {
    /// 快进快退一次几秒。
    pub enum SeekStep {
        One => ("1 s", "1 秒"),
        Five => ("5 s", "5 秒"),
        Ten => ("10 s", "10 秒"),
        Fifteen => ("15 s", "15 秒"),
        Thirty => ("30 s", "30 秒"),
    }
}

choice! {
    /// 长按快进的倍速。
    pub enum HoldRate {
        OneAndHalf => ("1.5×", "1.5×"),
        Two => ("2.0×", "2.0×"),
        Three => ("3.0×", "3.0×"),
        Four => ("4.0×", "4.0×"),
    }
}

choice! {
    /// 控制栏停留几秒。
    pub enum BarStay {
        One => ("1 s", "1 秒"),
        Two => ("2 s", "2 秒"),
        Three => ("3 s", "3 秒"),
        Five => ("5 s", "5 秒"),
    }
}

choice! {
    /// 媒体库按观看状态筛选。
    pub enum LibraryFilter {
        All => ("All", "全部"),
        Watching => ("Watching", "在看"),
        Unwatched => ("Not started", "没看"),
        Finished => ("Finished", "看完"),
    }
}

choice! {
    /// 媒体库的排序。
    pub enum LibrarySort {
        Added => ("Recently added", "最近加入"),
        Name => ("Name", "名称"),
        Watched => ("Recently watched", "最近观看"),
    }
}

choice! {
    /// 设置页里能恢复默认的一类。
    pub enum Section {
        Play => ("Playback", "播放"),
        Picture => ("Picture", "画面"),
        Danmaku => ("Danmaku", "弹幕"),
        Keys => ("Shortcuts", "快捷键"),
    }
}

choice! {
    /// Bangumi 账号登录到哪一步了。
    pub enum AccountPhase {
        SignedOut => ("Signed out", "未登录"),
        /// 浏览器里正在授权（OAuth）。
        Authorizing => ("Authorizing", "授权中"),
        /// 正在用令牌登录。
        Checking => ("Signing in", "登录中"),
        SignedIn => ("Signed in", "已登录"),
    }
}

/// 登录后“观看记录”里的一部番：Bangumi 上在看的条目，最近改动的在前。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct WatchingShow {
    /// Bangumi 的条目编号。
    pub id: i64,
    pub title: String,
    pub poster: MediaSource,
    pub has_poster: bool,
    /// 最后一次改动：“今天 20:00”“11月24日”。
    pub when: String,
    /// 看了几话、一共几话（不知道时是 0）。
    pub watched: i64,
    pub total: i64,
    /// 进度条画多长，0 到 1。
    pub bar: f64,
}

choice! {
    /// 关于页里的链接。
    pub enum Link {
        Source => ("GitHub", "GitHub"),
        Dandanplay => ("dandanplay", "弹弹play"),
        Tmdb => ("TMDB", "TMDB"),
        BangumiData => ("bangumi-data", "bangumi-data"),
    }
}

/// 顶栏里的一页：开着就显示在顶栏上。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct NavItem {
    pub id: i64,
    pub page: Page,
    pub on: bool,
}

/// 一个屏蔽词；写成 `/…/` 的是正则表达式。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Word {
    pub id: i64,
    pub text: String,
}

/// 每个操作的按键，例如 `shift+right`：修饰键 `cmd`、`ctrl`、`alt`、`shift` 按这个顺序，最后是一个键。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct Keys {
    pub play: String,
    pub rewind: String,
    pub forward: String,
    pub previous: String,
    pub next: String,
    pub skip: String,
    pub faster: String,
    pub slower: String,
    pub normal_speed: String,
    pub hold: String,
    /// 长按快进键帽上写的键，例如“→”。
    pub hold_label: String,
    pub louder: String,
    pub quieter: String,
    pub mute: String,
    pub danmaku: String,
    pub danmaku_panel: String,
    pub subtitle: String,
    pub audio: String,
    pub fullscreen: String,
    pub exit_fullscreen: String,
    pub episodes: String,
    pub info: String,
}

/// 播放页选集里的一集。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct PlayEpisode {
    pub id: i64,
    /// “第8话”。
    pub code: String,
    pub title: String,
    pub thumb: MediaSource,
    pub has_thumb: bool,
    /// “已看完”“看到 35%”“正在播放”“未找到”，没看过时为空。
    pub note: String,
    pub current: bool,
    /// 本地有这一集的文件。
    pub local: bool,
    /// 看到一半时缩略图下面的进度，0 到 1；没看或看完时为 0。
    pub bar: f64,
}

/// 播放信息的一行。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct InfoRow {
    pub id: i64,
    pub key: String,
    pub value: String,
}

/// 字幕页的一条字幕轨。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct SubtitleRow {
    /// mpv 的轨道编号。
    pub id: i64,
    /// “中文 (Subtitle track 0)”。
    pub name: String,
    /// “语言：中文”，导入的写“导入的文件”。
    pub note: String,
    pub on: bool,
}

/// 弹幕列表的一条。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct DanmakuLine {
    pub id: i64,
    /// 出现时间，`7:03`。
    pub time: String,
    pub text: String,
    /// 离现在的播放位置最近的那一条。
    pub now: bool,
}

/// 手动匹配时搜到的一部作品。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct MatchAnime {
    pub id: i64,
    pub title: String,
    /// “TV动画 · 12 话”。
    pub note: String,
    pub chosen: bool,
}

/// 手动匹配时选中作品的一集。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct MatchEpisode {
    pub id: i64,
    pub title: String,
    pub chosen: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct State {
    /// 已经打开了一个视频；在此之前窗口显示首页。
    pub has_video: bool,
    /// 视频视图播放的内容。只在 `has_video` 为真时有意义。
    pub source: MediaSource,
    /// 当前视频的弹幕阶段。
    pub danmaku: DanmakuStatus,
    /// 弹幕已加载：下面的作品、剧集和条数有意义。
    pub danmaku_matched: bool,
    /// 识别出的作品标题。
    pub danmaku_anime: String,
    /// 识别出的剧集标题。
    pub danmaku_episode: String,
    /// 取回的弹幕条数。
    pub danmaku_count: i64,
    /// 弹幕获取失败的原因；没有失败时为空。
    pub danmaku_error: String,
    /// 弹幕显示在画面上；换视频时保持不变。
    pub danmaku_visible: bool,

    /// 每打开一次视频加一（同一个文件重新打开也算），界面借此知道换了片。
    pub opened: i64,
    /// 音量，0 到 1；换视频时保持不变。
    pub volume: f64,
    /// 静音着；换视频时保持不变。
    pub muted: bool,

    /// 继续播放：每部番只留最近看的一集，最近的在前。
    pub recents: Vec<Recent>,
    /// `recents` 的个数。
    pub recent_count: i64,
    /// 首页大卡正在显示的那一部推荐：没有或一个。
    pub hero: Vec<HomeShow>,
    /// 大卡的翻页点，每部推荐一个（最多 6 个）。
    pub hero_dots: Vec<HeroDot>,
    /// 右边两张卡空着（继续播放不够两部）时放的推荐，按先后用；最多两部，不和大卡里的重复。
    pub side_picks: Vec<HomeShow>,
    /// 首页大图旁的记号：到了 102，大图就滚出去了。
    pub home_marks: Vec<HomeMark>,

    /// 今天更新的新番，和今天是星期几。
    pub today: Vec<ShinAnime>,
    pub today_count: i64,
    pub today_day: Weekday,

    /// 本季新番列表的阶段。
    pub shin: ShinStatus,
    /// 缓存的新番列表是上一季或更早取的，应当刷新。
    pub shin_outdated: bool,
    /// 列表是哪一年（文字，免得显示成 2,026）、从几月开始的那一季；没有列表时年份为空。
    pub shin_year: String,
    pub shin_month: i64,
    /// 正在看哪一天更新的新番；默认是今天。
    pub shin_day: Weekday,
    /// 周一到周日的按钮。
    pub shin_days: Vec<DayChip>,
    /// `shin_day` 那天更新的新番。
    pub shin_shown: Vec<ShinAnime>,
    /// `shin_shown` 的个数。
    pub shin_count: i64,
    /// 获取新番失败的原因；没有失败时为空。
    pub shin_error: String,

    /// 新番时间表页。
    pub schedule: Schedule,

    /// 媒体库里的文件夹，按添加顺序。
    pub folders: Vec<Folder>,
    /// `folders` 的个数。
    pub folder_count: i64,

    /// 媒体库海报墙，按作品名排好。
    pub series: Vec<Series>,
    /// `series` 的个数。
    pub series_count: i64,
    /// 媒体库页显示的番：按筛选和排序，编号和 `series` 里的一样。
    pub library_shown: Vec<Series>,
    pub library_filter: LibraryFilter,
    pub library_sort: LibrarySort,
    /// 各个筛选下有几部。
    pub count_all: i64,
    pub count_watching: i64,
    pub count_unwatched: i64,
    pub count_finished: i64,
    /// 还有文件夹在扫描或识别。
    pub library_scanning: bool,
    /// 从媒体库隐藏了的番，按作品名排好；编号只在这个列表里用（`RestoreSeries`）。
    pub hidden_series: Vec<Series>,
    pub hidden_count: i64,

    /// 番剧详情页打开着：窗口不显示导航，只显示这一页。
    pub detail_open: bool,
    /// 作品名。
    pub detail_title: String,
    /// 日文标题；没有或和作品名一样时为空。
    pub detail_native_title: String,
    pub detail_poster: MediaSource,
    pub detail_has_poster: bool,

    /// 背景图：没有或一张。
    pub detail_backdrop: Vec<Backdrop>,
    /// 背景在轮换（不固定，而且有不止一张剧照）：界面定时换下一张。
    pub detail_rotates: bool,
    /// 背景固定一张；每部番各记各的，默认轮换。
    pub detail_fixed: bool,
    /// 有不止一张剧照可以切换。
    pub detail_can_switch: bool,
    /// 弹弹play 的资料已经有了（下面的评分、类别、简介等有意义）。
    pub detail_known: bool,
    /// 正在向弹弹play 取资料。
    pub detail_loading: bool,
    /// 取资料失败的原因；没有失败时为空。
    pub detail_error: String,
    /// 综合评分，0 到 10；没有评分时为 0。
    pub detail_rating: f64,
    /// 评分写成一位小数。
    pub detail_rating_text: String,
    /// 作品类别，例如“TV动画”。
    pub detail_kind: String,
    /// 开播的年份（文字，免得显示成 2,026）和月份；`detail_has_premiere` 为假时没有意义。
    pub detail_year: String,
    pub detail_month: i64,
    pub detail_has_premiere: bool,
    /// 还在连载。
    pub detail_on_air: bool,
    pub detail_tags: Vec<DetailTag>,
    pub detail_summary: String,

    /// 正在看哪一组剧集，以及这一组的剧集。
    pub detail_group: DetailGroup,
    pub detail_episodes: Vec<DetailEpisode>,
    /// 有几个版本的那些集，按集数排好；没有重复时为空。
    pub detail_versions: Vec<DetailVersions>,
    /// 剧集条该滚到哪一集；`detail_strip_serial` 每变一次就滚一次。
    pub detail_strip_at: i64,
    pub detail_strip_serial: i64,
    /// 三组各有几集，弹弹play 列出的正片集数，和一集多少分钟（不知道时为 0）。
    pub detail_main_count: i64,
    pub detail_special_count: i64,
    pub detail_extra_count: i64,
    pub detail_episode_count: i64,
    pub detail_minutes: i64,
    /// 本地有可以播放的一集：“继续”按钮可用，播放 `detail_resume`。
    pub detail_can_resume: bool,
    pub detail_resume: MediaSource,
    /// 这部番看过（按钮写“继续”，否则写“播放”）。
    pub detail_started: bool,
    /// “继续”那一集看到总时长的几分之几，0 到 1。
    pub detail_resume_fraction: f64,

    /// 短评（第一页全部，保留换行）、一共多少条、来自哪个网站。
    pub detail_comments: Vec<DetailComment>,
    pub detail_comment_count: i64,
    pub detail_comment_source: String,
    /// 各站评分，按网站分组。
    pub detail_scores: Vec<DetailScoreSite>,
    pub detail_facts: Vec<DetailFact>,
    // ——Bangumi 账号——
    pub account_phase: AccountPhase,
    /// 这个构建能用 OAuth 登录（有 Bangumi 应用的凭证）；没有时只能用令牌。
    pub account_oauth: bool,
    /// 昵称和头像；没登录时为空。
    pub account_name: String,
    pub account_avatar: MediaSource,
    pub account_has_avatar: bool,
    /// 上次同步完的时候：“今天 20:05”；没同步过为空。
    pub account_synced: String,
    pub account_syncing: bool,
    /// 登录或同步出的问题，给用户看的一句话；没有时为空。
    pub account_problem: String,
    pub account_watching: Vec<WatchingShow>,
    // ——设置（存在硬盘上）——
    pub appearance: Appearance,
    pub start_page: Page,
    /// 首页、媒体库、新番时间表共用的背景图（本地文件的地址）；没选时为空，用白底。
    pub background: String,
    pub font_color: FontColor,
    /// 顶栏的页面，按顺序；关着的也在里面。
    pub nav: Vec<NavItem>,
    /// 顶栏上显示的页面（开着的那些）。
    pub nav_shown: Vec<NavItem>,
    pub resume: bool,
    pub auto_fullscreen: bool,
    pub after_end: AfterEnd,
    /// 下一话倒计时几秒。
    pub countdown: f64,
    pub skip_mode: SkipMode,
    /// 按 S 往后跳几秒。
    pub skip_seconds: f64,
    /// 快进快退几秒。
    pub seek_step: i64,
    /// 长按快进的倍速，乘以 10（15、20、30、40）。
    pub hold_speed: i64,
    pub keep_pitch: bool,
    /// 控制栏停留几秒。
    pub bar_stay: i64,
    /// 上面三项的档位，给选择器用。
    pub seek_choice: SeekStep,
    pub hold_choice: HoldRate,
    pub stay_choice: BarStay,
    pub chapter_marks: bool,
    pub heat_curve: bool,
    pub hover_preview: bool,
    pub hwdec: bool,
    /// 预缓存多少 MB。
    pub cache_mb: f64,
    pub upscale: Upscale,
    pub aspect: Aspect,
    pub fill: Fill,
    /// 弹幕不透明度，10 到 100。
    pub d_opacity: f64,
    pub d_size: f64,
    pub d_outline: f64,
    pub d_font: DanmakuFont,
    /// 显示区域，25 到 100。
    pub d_area: f64,
    pub d_seconds: f64,
    /// 行距，0 到 50（字号的百分之几）。
    pub d_gap: f64,
    pub d_overlap: bool,
    pub d_scroll: bool,
    pub d_top: bool,
    pub d_bottom: bool,
    pub d_colored: bool,
    pub d_merge: bool,
    pub blocked: Vec<Word>,
    pub blocked_count: i64,
    pub keys: Keys,
    /// 代理端口：填了就走 `http://127.0.0.1:端口`；0 是没填，直连。
    pub proxy_port: i64,
    pub network: Network,

    // ——播放页——
    /// 番名；没认出时是文件名。
    pub play_title: String,
    /// “第7话 星期六10点，在琵琶湖露台”；没认出时为空。
    pub play_subtitle: String,
    pub speed: f64,
    /// “1.0×”。
    pub speed_text: String,
    /// 正按住长按快进。
    pub fast: bool,
    pub has_previous: bool,
    pub has_next: bool,
    pub episodes: Vec<PlayEpisode>,
    pub episode_count: i64,
    /// 音量的百分数，0 到 100。
    pub volume_percent: i64,
    /// 每一章从哪里开始，0 到 1（第一章的 0 不算）。章节标记关着时为空。
    pub chapters: Vec<f64>,
    /// 弹幕热度，120 段，0 到 1。热度关着时为空。
    pub heat: Vec<f64>,
    /// 正在片头或片尾里，显示“跳过”按钮。
    pub skip_shown: bool,
    /// “到 2:09”。
    pub skip_label: String,
    /// 片头或片尾：按钮上写“跳过片头”还是“跳过片尾”。
    pub skip_outro: bool,
    /// 下一话倒计时卡片。
    pub next_shown: bool,
    pub next_left: i64,
    pub next_code: String,
    pub next_title: String,
    pub next_thumb: MediaSource,
    pub next_has_thumb: bool,
    pub info: Vec<InfoRow>,
    /// 字幕页：视频里的字幕轨和导入的字幕文件。
    pub subtitles: Vec<SubtitleRow>,
    pub subtitle_count: i64,
    /// 弹幕的时间偏移（秒），用户自己调的。
    pub danmaku_shift: f64,
    pub danmaku_shift_text: String,
    pub danmaku_lines: Vec<DanmakuLine>,
    /// 弹幕从哪里来：“弹弹play”或文件名。
    pub danmaku_source: String,
    pub danmaku_from_file: bool,
    /// 悬停预览图：图片和它是第几秒的画面。没有时 `preview_ready` 为假。
    pub preview: MediaSource,
    pub preview_ready: bool,
    // ——手动匹配——
    pub match_open: bool,
    pub match_file: String,
    pub match_busy: bool,
    pub match_animes: Vec<MatchAnime>,
    pub match_episodes: Vec<MatchEpisode>,
    pub match_folder: bool,
    pub match_ready: bool,
}

commands! {
    /// 打开一个视频文件并播放，同时识别它并获取弹幕。上次看到一半的，从那里接着播。
    OpenFile => fn open_file(file: MediaSource);

    /// 停止播放，回到首页。
    Close => fn close();

    /// 接着播；播到最后了就从头播。
    Play => fn play();

    Pause => fn pause();

    /// 在播就暂停，否则接着播。
    TogglePlay => fn toggle_play();

    /// 跳到总时长的 `fraction` 处（0 到 1）。还不知道总时长时不跳。
    Seek => fn seek(fraction: f64);

    /// 把音量设为 `volume`（0 到 1）。
    SetVolume => fn set_volume(volume: f64);

    /// 音量加 `step`（可以是负数），结果限制在 0 到 1。
    NudgeVolume => fn nudge_volume(step: f64);

    SetMuted => fn set_muted(muted: bool);

    ToggleMute => fn toggle_mute();

    /// 从现在的位置往后跳 `seconds` 秒，负数往前跳，结果限制在 0 到总时长。
    /// 连按时在上一次要跳到的位置上接着加减。
    Skip => fn skip(seconds: f64);

    /// 显示或隐藏画面上的弹幕。
    ToggleDanmaku => fn toggle_danmaku();

    /// 重新整理继续观看：去掉文件已经不在了的视频。
    RefreshRecents => fn refresh_recents();

    /// 准备本季新番列表：有缓存就读缓存，从没取过才向弹弹play 取一次。
    /// 已经准备过则什么也不做。
    LoadShin => fn load_shin();

    /// 向弹弹play 重新取本季新番列表，替换缓存。
    RefreshShin => fn refresh_shin();

    /// 只显示 `day` 那天更新的新番。
    ShowDay => fn show_day(day: Weekday);

    /// 新番时间表看 `day` 那天（这一周的）。
    ShowScheduleDay => fn show_schedule_day(day: Weekday);

    /// 把一个文件夹加入媒体库，并在后台数出里面的视频。
    AddFolder => fn add_folder(folder: MediaSource);

    /// 重新扫描所有文件夹：归出番剧，对还没认出的每部请弹弹play 认一集。
    RefreshLibrary => fn refresh_library();

    /// 打开海报墙上编号为 `id` 的番的详情页。
    OpenSeries => fn open_series(id: i64);

    /// 打开弹弹play 作品 `anime_id`（例如本季新番里的一部）的详情页。
    OpenAnime => fn open_anime(anime_id: i64);

    /// 关掉详情页，回到原来那一页。
    CloseDetails => fn close_details();

    /// 不管缓存，向弹弹play 重新取详情页的资料。
    RefreshDetails => fn refresh_details();

    /// 剧集条只显示 `group` 这一组。
    ShowGroup => fn show_group(group: DetailGroup);

    /// 剧集条从现在最前面的那一集（编号 `at`）往后翻 `pages` 屏，负数往前翻。
    PageEpisodes => fn page_episodes(at: i64, pages: i64);

    /// 把“继续”指向的那一集记成看完了。
    MarkWatched => fn mark_watched();

    /// 背景固定一张（`fixed` 为真），或轮换。每部番各记各的。
    SetBackdropFixed => fn set_backdrop_fixed(fixed: bool);

    /// 首页出现：从本季新番里挑推荐（要先有新番列表，没缓存的详情在后台取），为推荐和继续播放准备剧照。
    LoadHome => fn load_home();

    /// 首页大卡换成翻页点编号为 `id` 的那一部。
    ShowHero => fn show_hero(id: i64);

    /// 首页大卡往后换 `step` 部，负数往前，到头了从另一头接着来。
    StepHero => fn step_hero(step: i64);

    /// 把继续播放里编号为 `id` 的那一集记成看完了。
    FinishRecent => fn finish_recent(id: i64);

    /// 把继续播放里编号为 `id` 的那一部从首页拿掉（看到哪里不变）；再播放这部番时又会回来。
    HideRecent => fn hide_recent(id: i64);

    /// 忘掉详情页这部番每一集看到哪里。
    ClearProgress => fn clear_progress();

    /// 背景换下一张剧照；固定着的就固定在换到的那一张上。
    NextBackdrop => fn next_backdrop();

    /// 把编号为 `id` 的文件夹移出媒体库；不删除任何文件。
    RemoveFolder => fn remove_folder(id: i64);
    SetAppearance => fn set_appearance(appearance: Appearance);

    SetFontColor => fn set_font_color(color: FontColor);

    /// 设置代理端口（1 到 65535），以后的请求走 `http://127.0.0.1:端口`；0 是清空，直连。
    /// 测过网络的话按新设置再测一遍。
    SetProxyPort => fn set_proxy_port(port: i64);

    /// 按现在的网络设置测一遍各服务连不连得上，和出口 IP 在哪。
    CheckNetwork => fn check_network();

    SetStartPage => fn set_start_page(page: Page);

    /// 用 `image` 这张图当首页、媒体库、新番时间表的背景（存一份副本，原图挪走了也还在）。
    SetBackground => fn set_background(image: MediaSource);

    /// 不用背景图，回到白底。
    ClearBackground => fn clear_background();

    /// 用 Bangumi 的 OAuth 登录：打开浏览器授权，授权完自动回来。
    SignIn => fn sign_in();

    /// 浏览器授权完转到了回调地址 `url`（安卓：系统把 `nkuplay://callback?code=…&state=…`
    /// 交回应用），拿它换令牌。Windows 在本机端口上自己接，用不着。
    FinishSignIn => fn finish_sign_in(url: String);

    /// 不等浏览器授权了。
    CancelSignIn => fn cancel_sign_in();

    /// 用 next.bgm.tv 生成的令牌登录。
    SignInWithToken => fn sign_in_with_token(token: String);

    /// 在浏览器里打开 next.bgm.tv 生成令牌的那一页。
    OpenTokenPage => fn open_token_page();

    /// 退出登录：忘掉令牌和同步下来的记录（本机的观看进度不动）。
    SignOut => fn sign_out();

    /// 马上和 Bangumi 同步一次。
    SyncAccount => fn sync_account();

    /// 顶栏显示或不显示这一页；至少留一页。
    ShowPage => fn show_page(page: Page, on: bool);

    /// 把顶栏第 `from` 个页面挪到第 `to` 个（从 0 数）。
    MovePage => fn move_page(from: i64, to: i64);

    SetToggle => fn set_toggle(toggle: Toggle, on: bool);

    SetAmount => fn set_amount(amount: Amount, value: f64);

    SetSeekStep => fn set_seek_step(step: SeekStep);

    SetHoldRate => fn set_hold_rate(rate: HoldRate);

    SetBarStay => fn set_bar_stay(stay: BarStay);

    SetAfterEnd => fn set_after_end(after: AfterEnd);

    SetSkipMode => fn set_skip_mode(mode: SkipMode);

    SetUpscale => fn set_upscale(upscale: Upscale);

    SetAspect => fn set_aspect(aspect: Aspect);

    SetFill => fn set_fill(fill: Fill);

    SetDanmakuFont => fn set_danmaku_font(font: DanmakuFont);

    /// 加一个屏蔽词；空的、重复的不加。
    AddBlocked => fn add_blocked(text: String);

    RemoveBlocked => fn remove_blocked(id: i64);

    /// 换一个操作的按键；空的表示不用按键。
    SetKey => fn set_key(action: KeyAction, keys: String);

    /// 这一类设置恢复默认。
    ResetSection => fn reset_section(section: Section);

    /// 用浏览器打开关于页里的链接。
    OpenLink => fn open_link(link: Link);

    /// 播放速度，0.25 到 4。
    SetSpeed => fn set_speed(speed: f64);

    /// 在当前速度上加减。
    NudgeSpeed => fn nudge_speed(step: f64);

    /// 按住长按快进键（为真）或松开。
    SetFast => fn set_fast(fast: bool);

    /// 跳过片头或片尾。
    SkipPart => fn skip_part();

    /// 往后跳“手动跳过”的秒数。
    SkipAhead => fn skip_ahead();

    PlayPrevious => fn play_previous();

    PlayNext => fn play_next();

    CancelNext => fn cancel_next();

    /// 播放选集里的一集。
    PlayEpisode => fn play_episode(id: i64);

    CycleSubtitle => fn cycle_subtitle();

    CycleAudio => fn cycle_audio();

    AddSubtitle => fn add_subtitle(file: MediaSource);

    /// 显示第 `id` 条字幕轨。
    SelectSubtitle => fn select_subtitle(id: i64);

    /// 读一遍播放信息。
    LoadInfo => fn load_info();

    /// 弹幕列表：现在播放位置附近的弹幕，有 `query` 时是含有它的全部。
    ListDanmaku => fn list_danmaku(query: String);

    /// 屏蔽列表里的这一条（加成屏蔽词）。
    BlockLine => fn block_line(id: i64);

    /// 在弹幕时间偏移上加减（秒）。
    NudgeShift => fn nudge_shift(step: f64);

    /// 重新获取这一集的弹幕。
    RefetchDanmaku => fn refetch_danmaku();

    /// 加载一个弹幕文件（弹弹play 的 xml 或 json）。
    LoadDanmakuFile => fn load_danmaku_file(file: MediaSource);

    /// 悬停预览：鼠标在进度条的第几分之几处；负数表示移开了。
    Peek => fn peek(fraction: f64);

    /// 打开手动匹配。
    OpenMatch => fn open_match();

    CloseMatch => fn close_match();

    SearchMatch => fn search_match(query: String);

    ChooseAnime => fn choose_anime(id: i64);

    ChooseEpisode => fn choose_episode(id: i64);

    SetMatchFolder => fn set_match_folder(on: bool);

    /// 按选好的那一集取弹幕，记住这个文件（勾选时连同文件夹里的其他集）是这部番。
    ConfirmMatch => fn confirm_match();

    /// 这个文件不加载弹幕。
    SkipDanmaku => fn skip_danmaku();

    /// 往前（负数）或往后跳几个“快进快退”的步长。
    SeekSteps => fn seek_steps(steps: i64);

    SetLibraryFilter => fn set_library_filter(filter: LibraryFilter);

    SetLibrarySort => fn set_library_sort(sort: LibrarySort);

    /// 接着看这部番：看到一半的那一集，或看完的下一集。
    ResumeSeries => fn resume_series(id: i64);

    /// 把这部番的每一集都记成看完。
    FinishSeries => fn finish_series(id: i64);

    /// 从媒体库隐藏这部番（文件不动）。
    HideSeries => fn hide_series(id: i64);

    /// 把隐藏了的番（`hidden_series` 里的编号）放回海报墙。
    RestoreSeries => fn restore_series(id: i64);

    /// 忘掉这部番是哪部作品，重新问弹弹play。
    ReidentifySeries => fn reidentify_series(id: i64);

    /// 在资源管理器里打开这部番所在的文件夹。
    RevealSeries => fn reveal_series(id: i64);
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_command_round_trips_through_json() {
        let command = Command::Seek { fraction: 0.5 };
        let json = serde_json::to_string(&command).unwrap();
        assert_eq!(json, r#"{"command":"seek","fraction":0.5}"#);
        assert_eq!(
            serde_json::to_string(&Command::Close {}).unwrap(),
            r#"{"command":"close"}"#
        );
        assert_eq!(serde_json::from_str::<Command>(&json).unwrap(), command);
        let open: Command =
            serde_json::from_str(r#"{"command":"open_file","file":"file:///C:/a.mkv"}"#).unwrap();
        assert_eq!(
            open,
            Command::OpenFile {
                file: MediaSource::new("file:///C:/a.mkv")
            }
        );
    }

    #[test]
    fn a_choice_lists_its_options_and_names_them() {
        assert_eq!(Weekday::ALL.len(), 7);
        assert_eq!(Weekday::ALL[0], Weekday::Monday);
        assert_eq!(Appearance::System.label(Lang::ZhHans), "跟随系统");
        assert_eq!(Appearance::System.label(Lang::En), "System");
        assert_eq!(Weekday::Friday.long_label(Lang::ZhHans), "星期五");
    }
}
