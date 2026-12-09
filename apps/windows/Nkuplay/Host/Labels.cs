using uniffi.nkuplay_protocol;

namespace Nkuplay.Host;

/// <summary>界面上的文字。现在只有简体中文；以后换成资源文件做多语言。</summary>
internal static class Labels
{
    public static string Of(Page page) => page switch
    {
        Page.Home => "首页",
        Page.Library => "媒体库",
        Page.Schedule => "新番时间表",
        _ => page.ToString(),
    };

    public static string Of(Weekday day) => day switch
    {
        Weekday.Monday => "周一",
        Weekday.Tuesday => "周二",
        Weekday.Wednesday => "周三",
        Weekday.Thursday => "周四",
        Weekday.Friday => "周五",
        Weekday.Saturday => "周六",
        Weekday.Sunday => "周日",
        _ => day.ToString(),
    };

    /// <summary>日期后面的“星期五”。</summary>
    public static string Long(Weekday day) => day switch
    {
        Weekday.Monday => "星期一",
        Weekday.Tuesday => "星期二",
        Weekday.Wednesday => "星期三",
        Weekday.Thursday => "星期四",
        Weekday.Friday => "星期五",
        Weekday.Saturday => "星期六",
        Weekday.Sunday => "星期日",
        _ => day.ToString(),
    };

    public static string Of(LibraryFilter filter) => filter switch
    {
        LibraryFilter.All => "全部",
        LibraryFilter.Watching => "在看",
        LibraryFilter.Unwatched => "没看",
        LibraryFilter.Finished => "看完",
        _ => filter.ToString(),
    };

    public static string Of(LibrarySort sort) => sort switch
    {
        LibrarySort.Added => "最近加入",
        LibrarySort.Name => "名称",
        LibrarySort.Watched => "最近观看",
        _ => sort.ToString(),
    };

    public static string Of(DanmakuStatus status) => status switch
    {
        DanmakuStatus.Off => "未开启",
        DanmakuStatus.Unavailable => "未配置",
        DanmakuStatus.Matching => "正在识别…",
        DanmakuStatus.Loaded => "已加载",
        DanmakuStatus.NoMatch => "未识别",
        DanmakuStatus.Failed => "获取失败",
        _ => status.ToString(),
    };

    public static string Of(Appearance appearance) => appearance switch
    {
        Appearance.System => "跟随系统",
        Appearance.Light => "浅色",
        Appearance.Dark => "深色",
        _ => appearance.ToString(),
    };

    public static string Of(FontColor color) => color switch
    {
        FontColor.Auto => "默认",
        FontColor.Black => "黑色",
        FontColor.White => "白色",
        _ => color.ToString(),
    };

    public static string Of(NetPlace place) => place switch
    {
        NetPlace.Domestic => "国内网络",
        NetPlace.Abroad => "海外网络",
        _ => "网络",
    };

    public static string Of(NetStatus status) => status switch
    {
        NetStatus.Ok => "可用",
        NetStatus.Down => "不可用",
        _ => "检测中",
    };

    public static string Of(AfterEnd after) => after switch
    {
        AfterEnd.Next => "下一话",
        AfterEnd.Loop => "循环",
        AfterEnd.Stop => "暂停",
        AfterEnd.Back => "返回",
        _ => after.ToString(),
    };

    public static string Of(SkipMode mode) => mode switch
    {
        SkipMode.Off => "不提示",
        SkipMode.Button => "显示按钮",
        SkipMode.Auto => "自动跳过",
        _ => mode.ToString(),
    };

    public static string Of(Upscale upscale) => upscale switch
    {
        Upscale.Off => "关闭",
        Upscale.Light => "轻量",
        Upscale.Standard => "标准",
        Upscale.High => "高质量",
        _ => upscale.ToString(),
    };

    public static string Of(Aspect aspect) => aspect switch
    {
        Aspect.Auto => "跟随视频",
        Aspect.Wide => "16:9",
        Aspect.Classic => "4:3",
        Aspect.Cinema => "21:9",
        Aspect.Stretch => "填满",
        _ => aspect.ToString(),
    };

    public static string Of(Fill fill) => fill switch
    {
        Fill.Fit => "完整显示",
        Fill.Crop => "裁掉黑边",
        _ => fill.ToString(),
    };

    public static string Of(DanmakuFont font) => font switch
    {
        DanmakuFont.YaHei => "微软雅黑",
        DanmakuFont.Hei => "黑体",
        DanmakuFont.Deng => "等线",
        DanmakuFont.Song => "宋体",
        _ => font.ToString(),
    };

    public static string Of(SeekStep step) => step switch
    {
        SeekStep.One => "1 秒",
        SeekStep.Five => "5 秒",
        SeekStep.Ten => "10 秒",
        SeekStep.Fifteen => "15 秒",
        SeekStep.Thirty => "30 秒",
        _ => step.ToString(),
    };

    public static string Of(HoldRate rate) => rate switch
    {
        HoldRate.OneAndHalf => "1.5×",
        HoldRate.Two => "2.0×",
        HoldRate.Three => "3.0×",
        HoldRate.Four => "4.0×",
        _ => rate.ToString(),
    };

    public static string Of(BarStay stay) => stay switch
    {
        BarStay.One => "1 秒",
        BarStay.Two => "2 秒",
        BarStay.Three => "3 秒",
        BarStay.Five => "5 秒",
        _ => stay.ToString(),
    };

    public static string Of(Toggle toggle) => toggle switch
    {
        Toggle.Resume => "从上次的位置继续",
        Toggle.AutoFullscreen => "自动全屏",
        Toggle.KeepPitch => "倍速时保持音调",
        Toggle.Chapters => "章节标记",
        Toggle.Heat => "弹幕热度",
        Toggle.Preview => "悬停预览图",
        Toggle.Hwdec => "硬件解码",
        Toggle.Overlap => "允许重叠",
        Toggle.Scroll => "滚动",
        Toggle.Top => "顶部",
        Toggle.Bottom => "底部",
        Toggle.Colored => "彩色",
        Toggle.Merge => "合并重复",
        _ => toggle.ToString(),
    };

    public static string Of(Amount amount) => amount switch
    {
        Amount.Countdown => "下一话倒计时",
        Amount.SkipSeconds => "手动跳过",
        Amount.SeekStep => "快进快退",
        Amount.HoldSpeed => "长按倍速",
        Amount.BarStay => "控制栏停留",
        Amount.Cache => "预缓存",
        Amount.Opacity => "不透明度",
        Amount.Size => "字号",
        Amount.Outline => "描边",
        Amount.Area => "显示区域",
        Amount.ScrollTime => "滚动时间",
        Amount.Gap => "行距",
        _ => amount.ToString(),
    };

    public static string Of(KeyAction action) => action switch
    {
        KeyAction.Play => "播放 / 暂停",
        KeyAction.Rewind => "快退",
        KeyAction.Forward => "快进",
        KeyAction.Previous => "上一话",
        KeyAction.Next => "下一话",
        KeyAction.Skip => "跳过",
        KeyAction.Faster => "加快 0.1",
        KeyAction.Slower => "减慢 0.1",
        KeyAction.NormalSpeed => "恢复 1 倍",
        KeyAction.Hold => "长按快进",
        KeyAction.Louder => "增大音量",
        KeyAction.Quieter => "减小音量",
        KeyAction.Mute => "静音",
        KeyAction.Danmaku => "显示 / 隐藏弹幕",
        KeyAction.DanmakuPanel => "弹幕面板",
        KeyAction.Subtitle => "切换字幕",
        KeyAction.Audio => "切换音轨",
        KeyAction.Fullscreen => "全屏",
        KeyAction.ExitFullscreen => "退出全屏",
        KeyAction.Episodes => "选集",
        KeyAction.Info => "播放信息",
        _ => action.ToString(),
    };

    public static string Of(Link link) => link switch
    {
        Link.Source => "GitHub",
        Link.Dandanplay => "弹弹play",
        Link.Tmdb => "TMDB",
        Link.BangumiData => "bangumi-data",
        _ => link.ToString(),
    };

    /// <summary>一个数，整数不写小数点，否则留一位（描边 1.5、滚动 8.5 秒）。</summary>
    public static string Number(double value) => value.ToString(Math.Abs(value % 1) < 0.001 ? "0" : "0.#");

    /// <summary>
    /// 快捷键的几个键帽，例如 <c>shift+left</c> 是“Shift”“←”；没有按键时为空。
    /// <c>cmd</c> 和 <c>ctrl</c> 在 Windows 上都写 Ctrl。
    /// </summary>
    public static string[] KeyCaps(string keys) =>
        string.IsNullOrWhiteSpace(keys) ? [] : keys.Split('+').Select(KeyCap).ToArray();

    private static string KeyCap(string part) => part switch
    {
        "cmd" or "ctrl" => "Ctrl",
        "alt" => "Alt",
        "shift" => "Shift",
        "space" => "空格",
        "escape" => "Esc",
        "return" => "Enter",
        "tab" => "Tab",
        "delete" => "Delete",
        "up" => "↑",
        "down" => "↓",
        "left" => "←",
        "right" => "→",
        "home" => "Home",
        "end" => "End",
        "pageup" => "PgUp",
        "pagedown" => "PgDn",
        _ => part.ToUpperInvariant(),
    };

    /// <summary>播到哪里，例如 <c>12:34</c>；一小时以上写成 <c>1:02:03</c>。</summary>
    public static string Clock(double seconds, bool hours)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return hours ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{(int)time.TotalMinutes}:{time:ss}";
    }
}
