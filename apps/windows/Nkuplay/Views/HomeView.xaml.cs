using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Views;

/// <summary>继续播放里的一张卡片。</summary>
public sealed class RecentCard
{
    public required string Url { get; init; }
    public required string Title { get; init; }
    /// <summary>“35% · 第11话 魔女克芮丝”。</summary>
    public required string Note { get; init; }
    public ImageSource? Picture { get; init; }
    /// <summary>进度条的长度（卡片宽 260）。</summary>
    public double BarWidth { get; init; }
}

public sealed partial class HomeView : UserControl
{
    private EngineHost? engine;
    private MainWindow? window;
    private Recent[] shown = [];

    public HomeView()
    {
        InitializeComponent();
    }

    internal void Attach(EngineHost engine, MainWindow window)
    {
        this.engine = engine;
        this.window = window;
    }

    internal void Update(State state)
    {
        // 继续播放变了才重建卡片：状态每秒都会变，图片重新加载会闪。
        if (state.Recents.SequenceEqual(shown))
        {
            return;
        }
        shown = state.Recents;
        Recents.ItemsSource = state.Recents.Select(recent => new RecentCard
        {
            Url = recent.Source.Url,
            Title = recent.Title,
            Note = recent.Episode == "" ? $"{recent.Percent}%" : $"{recent.Percent}% · {recent.Episode}",
            Picture = Picture(recent),
            BarWidth = 260 * recent.Bar,
        }).ToList();
        Empty.Visibility = state.Recents.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>卡片上的画面：离开时的，没有用海报。</summary>
    private static ImageSource? Picture(Recent recent)
    {
        var url = recent.HasShot ? recent.Shot.Url : recent.HasPoster ? recent.Poster.Url : null;
        return url is null ? null : new BitmapImage(new Uri(url));
    }

    private void OnRecent(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RecentCard card)
        {
            engine?.Send(new Command.OpenFile(new MediaSource(card.Url)));
        }
    }

    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        if (window is not null)
        {
            await window.PickAndOpenAsync();
        }
    }
}
