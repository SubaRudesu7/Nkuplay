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
        Page.History => "观看历史",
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

    /// <summary>播到哪里，例如 <c>12:34</c>；一小时以上写成 <c>1:02:03</c>。</summary>
    public static string Clock(double seconds, bool hours)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return hours ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{(int)time.TotalMinutes}:{time:ss}";
    }
}
