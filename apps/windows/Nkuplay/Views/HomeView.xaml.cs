using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;
using Page = uniffi.nkuplay_protocol.Page;

namespace Nkuplay.Views;

/// <summary>继续播放里的一张卡片。</summary>
public sealed class RecentCard
{
    public required string Url { get; init; }
    public required string Title { get; init; }
    /// <summary>“35% · 第11话 魔女克芮丝”。</summary>
    public required string Note { get; init; }
    public ImageSource? Picture { get; init; }
    public Visibility NoPicture => Picture is null ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>进度条的长度（卡片宽 260）。</summary>
    public double BarWidth { get; init; }
}

/// <summary>一张海报：本季新番里的一部作品（点开详情），或媒体库里的一部番。</summary>
public sealed class PosterCard
{
    public required long Id { get; init; }
    /// <summary>是媒体库海报墙上的一部（按编号打开），否则是弹弹play 的作品编号。</summary>
    public bool Series { get; init; }
    public required string Title { get; init; }
    public ImageSource? Picture { get; init; }
    /// <summary>播出时间，例如“22:30”；没有时为空。</summary>
    public string Time { get; init; } = "";
    public Visibility HasTime => Time == "" ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>
/// 首页：顶上一张大图（继续播放里的番轮着换），下面是继续播放、今天更新、本季新番和媒体库。
/// 大图在顶栏下面，滚过去以后顶栏换回页面底色（见 <see cref="HeroUnderTitleBarChanged"/>）。
/// </summary>
public sealed partial class HomeView : UserControl
{
    /// <summary>大图多高；滚过这么多（减去顶栏）就算滚出去了。</summary>
    private const double HeroHeight = 520;
    private const double TitleBarHeight = 48;

    private EngineHost? engine;
    private MainWindow? window;
    private State? state;

    // 上次显示的，变了才重建（状态每秒都会变，图片重新加载会闪）。
    private Recent[] shownRecents = [];
    private ShinAnime[] shownToday = [];
    private ShinAnime[] shownShin = [];
    private Series[] shownSeries = [];
    private DayChip[] shownDays = [];
    private string shownHero = "";
    private ShinStatus? seenShin;
    private bool heroOnA = true;
    private bool heroUnderTitleBar;

    /// <summary>几部番慢慢轮换。</summary>
    private readonly DispatcherTimer rotate = new() { Interval = TimeSpan.FromSeconds(8) };

    /// <summary>顶栏下面现在是不是大图（顶栏要用白字）。</summary>
    internal event Action<bool>? HeroUnderTitleBarChanged;

    public HomeView()
    {
        InitializeComponent();
        rotate.Tick += (_, _) => engine?.Send(new Command.StepHero(1));
        // 横着的几排：滚轮交给整页往下滚，按住 Shift 才横着滚。
        foreach (var row in new[] { Recents, Today, Shin, Library })
        {
            row.PointerWheelChanged += OnRowWheel;
        }
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => OnShownChanged());
    }

    internal void Attach(EngineHost engine, MainWindow window)
    {
        this.engine = engine;
        this.window = window;
    }

    internal void Update(State state)
    {
        this.state = state;
        // 第一次显示首页、或新番列表变了时，准备新番列表和大图：有缓存读缓存，没有才去取。
        if (Visibility == Visibility.Visible && seenShin != state.Shin)
        {
            seenShin = state.Shin;
            engine?.Send(new Command.LoadShin());
            engine?.Send(new Command.LoadHome());
        }
        UpdateHero(state);
        UpdateRecents(state);
        UpdateToday(state);
        UpdateShin(state);
        UpdateLibrary(state);
        var rotating = Visibility == Visibility.Visible && state.RecentCount > 1;
        if (rotating && !rotate.IsEnabled)
        {
            rotate.Start();
        }
        else if (!rotating)
        {
            rotate.Stop();
        }
    }

    private void OnShownChanged()
    {
        if (Visibility == Visibility.Visible)
        {
            // 换到别的页再回来，从头开始。
            Scroller.ChangeView(null, 0, null, true);
            if (state is not null)
            {
                seenShin = null;
                Update(state);
            }
        }
        else
        {
            rotate.Stop();
        }
        TellTitleBar();
    }

    // ——大图——

    private void UpdateHero(State state)
    {
        var shown = state.Hero.FirstOrDefault();
        Hero.Visibility = shown is null ? Visibility.Collapsed : Visibility.Visible;
        Sections.Padding = new Thickness(0, shown is null ? 84 : 450, 0, 56);
        if (shown is null)
        {
            shownHero = "";
            TellTitleBar();
            return;
        }
        HeroTitle.Text = shown.Title;
        HeroKind.Text = shown.Kind;
        HeroKindTag.Visibility = shown.Kind == "" ? Visibility.Collapsed : Visibility.Visible;
        HeroWatched.Text = shown.Episode == "" ? $"看到 {shown.Percent}%" : $"你看到 {shown.Episode} · {shown.Percent}%";
        HeroPlayText.Text = shown.Part == "" ? "继续" : $"继续 {shown.Part}";
        HeroDetails.Visibility = shown.AnimeId > 0 ? Visibility.Visible : Visibility.Collapsed;
        HeroPager.Visibility = state.RecentCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        HeroBlur.Visibility = shown.HasBackdrop && !shown.Sharp ? Visibility.Visible : Visibility.Collapsed;

        // 换图时淡入淡出：两张轮着用。
        var picture = shown.HasBackdrop ? shown.Backdrop.Url : "";
        if (picture != shownHero)
        {
            shownHero = picture;
            var (next, last) = heroOnA ? (HeroPictureB, HeroPictureA) : (HeroPictureA, HeroPictureB);
            heroOnA = !heroOnA;
            next.Source = picture == "" ? null : new BitmapImage(new Uri(picture));
            next.Opacity = 1;
            last.Opacity = 0;
        }

        HeroDots.Children.Clear();
        foreach (var dot in state.HeroDots)
        {
            HeroDots.Children.Add(new Border
            {
                Width = dot.On ? 22 : 7,
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                Background = new SolidColorBrush(Microsoft.UI.Colors.White) { Opacity = dot.On ? 1 : 0.6 },
            });
        }
        TellTitleBar();
    }

    private void OnScrolled(object? sender, ScrollViewerViewChangedEventArgs e) => TellTitleBar();

    private void OnRowWheel(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift))
        {
            return;
        }
        var delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        Scroller.ChangeView(null, Scroller.VerticalOffset - delta, null);
        e.Handled = true;
    }

    /// <summary>大图还在顶栏下面吗：要有大图，而且没有滚出去。</summary>
    private void TellTitleBar()
    {
        var under = Visibility == Visibility.Visible
            && Hero.Visibility == Visibility.Visible
            && Scroller.VerticalOffset < HeroHeight - TitleBarHeight - 72;
        if (under != heroUnderTitleBar)
        {
            heroUnderTitleBar = under;
            HeroUnderTitleBarChanged?.Invoke(under);
        }
    }

    internal bool HeroUnderTitleBar => heroUnderTitleBar;

    private Recent? HeroShown => state?.Hero.FirstOrDefault();

    private void OnHeroPlay(object sender, RoutedEventArgs e)
    {
        if (HeroShown is { } shown)
        {
            engine?.Send(new Command.OpenFile(shown.Source));
        }
    }

    private void OnHeroDetails(object sender, RoutedEventArgs e)
    {
        if (HeroShown is { AnimeId: > 0 } shown)
        {
            engine?.Send(new Command.OpenAnime(shown.AnimeId));
        }
    }

    private void OnHeroPrevious(object sender, RoutedEventArgs e) => StepHero(-1);

    private void OnHeroNext(object sender, RoutedEventArgs e) => StepHero(1);

    /// <summary>点过箭头也接着从那一部往后换：重新计时。</summary>
    private void StepHero(long step)
    {
        engine?.Send(new Command.StepHero(step));
        if (rotate.IsEnabled)
        {
            rotate.Stop();
            rotate.Start();
        }
    }

    // ——几排卡片——

    private void UpdateRecents(State state)
    {
        RecentsEmpty.Visibility = state.Recents.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentsScroller.Visibility = state.Recents.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (state.Recents.SequenceEqual(shownRecents))
        {
            return;
        }
        shownRecents = state.Recents;
        Recents.ItemsSource = state.Recents.Select(recent => new RecentCard
        {
            Url = recent.Source.Url,
            Title = recent.Title,
            Note = recent.Episode == "" ? $"{recent.Percent}%" : $"{recent.Percent}% · {recent.Episode}",
            Picture = Picture(recent.HasShot ? recent.Shot : recent.HasPoster ? recent.Poster : null),
            BarWidth = 260 * recent.Bar,
        }).ToList();
    }

    private void UpdateToday(State state)
    {
        TodaySection.Visibility = state.TodayCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        TodayNote.Text = $"{Labels.Of(state.TodayDay)} · {state.TodayCount} 部";
        if (state.Today.SequenceEqual(shownToday))
        {
            return;
        }
        shownToday = state.Today;
        Today.ItemsSource = state.Today.Select(Poster).ToList();
    }

    private void UpdateShin(State state)
    {
        ShinSeason.Text = state.ShinYear == "" ? "" : $"{state.ShinYear} 年 {state.ShinMonth} 月";
        ShinRefresh.Visibility = state.ShinOutdated || state.ShinError != "" ? Visibility.Visible : Visibility.Collapsed;
        ShinRefresh.IsEnabled = state.Shin != ShinStatus.Loading;

        if (!state.ShinDays.SequenceEqual(shownDays))
        {
            shownDays = state.ShinDays;
            ShinDays.Children.Clear();
            foreach (var chip in state.ShinDays)
            {
                var day = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton
                {
                    Content = Labels.Of(chip.Day),
                    IsChecked = chip.On,
                    Style = (Style)Application.Current.Resources["NavPill"],
                };
                day.Click += (_, _) => engine?.Send(new Command.ShowDay(chip.Day));
                ShinDays.Children.Add(day);
            }
        }

        // 提示：过期、取失败、没有凭证、这一天没有。
        var message = state.Shin switch
        {
            ShinStatus.Unavailable => "这个版本没有弹弹play 的凭证，取不到新番列表。",
            ShinStatus.Failed => $"没能取到新番列表：{state.ShinError}。稍后可以点刷新再试。",
            ShinStatus.Loaded when state.ShinCount == 0 => "这一天没有更新的新番。",
            _ when state.ShinOutdated => "这是之前一季的列表，点刷新获取本季的。",
            _ => "",
        };
        ShinMessage.Text = message;
        ShinMessage.Visibility = message == "" ? Visibility.Collapsed : Visibility.Visible;

        var loading = state.Shin is ShinStatus.Loading or ShinStatus.NotLoaded;
        var shelf = state.Shin == ShinStatus.Loaded && state.ShinCount > 0 || loading;
        ShinScroller.Visibility = shelf ? Visibility.Visible : Visibility.Collapsed;
        if (loading)
        {
            // 还在取：八张骨架图。
            shownShin = [];
            Shin.ItemTemplate = (DataTemplate)Resources["SkeletonTemplate"];
            Shin.ItemsSource = Enumerable.Range(0, 8).Select(i => new PosterCard { Id = i, Title = "" }).ToList();
            return;
        }
        if (state.ShinShown.SequenceEqual(shownShin) && Shin.ItemTemplate == Resources["PosterTemplate"])
        {
            return;
        }
        shownShin = state.ShinShown;
        Shin.ItemTemplate = (DataTemplate)Resources["PosterTemplate"];
        Shin.ItemsSource = state.ShinShown.Select(Poster).ToList();
    }

    private void UpdateLibrary(State state)
    {
        LibraryScroller.Visibility = state.SeriesCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        LibraryEmpty.Visibility = state.SeriesCount > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (state.Series.SequenceEqual(shownSeries))
        {
            return;
        }
        shownSeries = state.Series;
        Library.ItemsSource = state.Series.Select(show => new PosterCard
        {
            Id = show.Id,
            Series = true,
            Title = show.Title,
            Picture = Picture(show.HasPoster ? show.Poster : null),
        }).ToList();
    }

    private static PosterCard Poster(ShinAnime anime) => new()
    {
        Id = anime.Id,
        Title = anime.Title,
        Picture = Picture(anime.HasPoster ? anime.Poster : null),
        Time = anime.Time,
    };

    internal static ImageSource? Picture(MediaSource? source) =>
        source is null || source.Url == "" ? null : new BitmapImage(new Uri(source.Url));

    // ——点击——

    private void OnRecent(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url })
        {
            engine?.Send(new Command.OpenFile(new MediaSource(url)));
        }
    }

    private void OnPoster(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PosterCard card })
        {
            engine?.Send(card.Series ? new Command.OpenSeries(card.Id) : new Command.OpenAnime(card.Id));
        }
    }

    private void OnRefreshShin(object sender, RoutedEventArgs e) => engine?.Send(new Command.RefreshShin());

    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        if (window is not null)
        {
            await window.PickAndOpenAsync();
        }
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        if (window is not null)
        {
            await window.PickAndAddFolderAsync();
        }
    }

    private void OnGoHistory(object sender, RoutedEventArgs e) => window?.Navigate(Page.History);

    private void OnGoSchedule(object sender, RoutedEventArgs e) => window?.Navigate(Page.Schedule);

    private void OnGoLibrary(object sender, RoutedEventArgs e) => window?.Navigate(Page.Library);
}
