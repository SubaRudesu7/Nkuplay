using uniffi.nkuplay_protocol;

namespace Nkuplay.Host;

/// <summary>
/// 界面上的文字。选项的名字由引擎给（protocol 的 <c>choice!</c>，安卓共用），这里只定用哪种语言；
/// 下面几样（数字、键帽、时间）是 Windows 界面自己的写法。
/// </summary>
internal static class Labels
{
    /// <summary>界面的语言。现在只有简体中文。</summary>
    public static readonly Lang Language = Lang.ZhHans;

    public static string Of(Page page) => page.Label(Language);

    public static string Of(Weekday day) => day.Label(Language);

    /// <summary>日期后面的“星期五”。</summary>
    public static string Long(Weekday day) => day.LongLabel(Language);

    public static string Of(LibraryFilter filter) => filter.Label(Language);

    public static string Of(LibrarySort sort) => sort.Label(Language);

    public static string Of(DanmakuStatus status) => status.Label(Language);

    public static string Of(Appearance appearance) => appearance.Label(Language);

    public static string Of(FontColor color) => color.Label(Language);

    public static string Of(NetPlace place) => place.Label(Language);

    public static string Of(NetStatus status) => status.Label(Language);

    public static string Of(AfterEnd after) => after.Label(Language);

    public static string Of(SkipMode mode) => mode.Label(Language);

    public static string Of(Upscale upscale) => upscale.Label(Language);

    public static string Of(Aspect aspect) => aspect.Label(Language);

    public static string Of(Fill fill) => fill.Label(Language);

    public static string Of(DanmakuFont font) => font.Label(Language);

    public static string Of(SeekStep step) => step.Label(Language);

    public static string Of(HoldRate rate) => rate.Label(Language);

    public static string Of(BarStay stay) => stay.Label(Language);

    public static string Of(Toggle toggle) => toggle.Label(Language);

    public static string Of(Amount amount) => amount.Label(Language);

    public static string Of(KeyAction action) => action.Label(Language);

    public static string Of(Link link) => link.Label(Language);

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
