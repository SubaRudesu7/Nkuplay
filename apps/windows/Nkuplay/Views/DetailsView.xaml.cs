using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Views;

/// <summary>剧集条里的一集。</summary>
public sealed class EpisodeCard
{
    public required long Id { get; init; }
    public required string Url { get; init; }
    public required bool Local { get; init; }
    /// <summary>“第7话 · 星期六10点，在琵琶湖露台”。</summary>
    public required string Heading { get; init; }
    /// <summary>“未找到”“已看完”“看到 40%”“本地有”。</summary>
    public required string Status { get; init; }
    public ImageSource? Thumb { get; init; }
    public double ThumbOpacity => Local ? 1 : 0.45;
    public double Percent { get; init; }
    public bool IsCurrent { get; init; }
    public bool IsFinished { get; init; }
    public Visibility Current => IsCurrent ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FinishedMark => IsFinished ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PlayMark => Local && !IsFinished && !IsCurrent ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ProgressShown => IsCurrent && Percent > 0 && !IsFinished ? Visibility.Visible : Visibility.Collapsed;
    public required Brush HeadingBrush { get; init; }
    public required Brush StatusBrush { get; init; }
}

/// <summary>
/// 番剧详情页：从海报墙或新番点进来，盖满窗口。上半部是选中那一集的剧照，左边和下面渐隐成页面底色托住文字；
/// 往下依次是横幅、剧集条、评论和资料，一起滚动。
/// </summary>
public sealed partial class DetailsView : UserControl
{
    /// <summary>一集缩略图的宽度加间距：剧集条按它算滚到第几集。</summary>
    private const double EpisodeStride = 248 + 22;

    private EngineHost? engine;
    private State? state;
    private DetailEpisode[] shownEpisodes = [];
    private long shownStripSerial = -1;
    private string shownBackdrop = "";
    private bool backdropOnA = true;
    private DetailComment[] shownComments = [];
    private bool shownExpanded;
    private readonly DispatcherTimer rotate = new() { Interval = TimeSpan.FromSeconds(8) };
    /// <summary>上次照着建的内容：状态每秒都会变，没变的部分不重建。</summary>
    private string shownOverview = "", shownTags = "", shownGroups = "", shownScores = "";

    /// <summary>`now` 和上次的不一样就记下来并返回真。</summary>
    private static bool Changed(ref string last, string now)
    {
        if (last == now)
        {
            return false;
        }
        last = now;
        return true;
    }

    public DetailsView()
    {
        InitializeComponent();
        rotate.Tick += (_, _) => engine?.Send(new Command.NextBackdrop());
        Episodes.LayoutUpdated += (_, _) => ScrollStrip();
    }

    /// <summary>拖动窗口用的区域：顶上那一行空着的地方。</summary>
    internal FrameworkElement DragRegion => DragArea;

    internal void Attach(EngineHost engine) => this.engine = engine;

    internal void Update(State state)
    {
        var opening = this.state?.DetailOpen != true && state.DetailOpen;
        this.state = state;
        if (!state.DetailOpen)
        {
            rotate.Stop();
            return;
        }
        if (opening)
        {
            Scroller.ChangeView(null, 0, null, true);
            shownStripSerial = -1;
            shownOverview = shownTags = shownGroups = shownScores = "";
        }
        UpdateBanner(state);
        UpdateBackdrop(state);
        UpdateGroups(state);
        UpdateEpisodes(state);
        UpdateBottom(state);
        if (state.DetailRotates && !rotate.IsEnabled)
        {
            rotate.Start();
        }
        else if (!state.DetailRotates)
        {
            rotate.Stop();
        }
    }

    // ——横幅和按钮——

    private void UpdateBanner(State state)
    {
        SmallTitle.Text = state.DetailTitle;
        Title.Text = state.DetailTitle;
        NativeTitle.Text = state.DetailNativeTitle;
        NativeTitle.Visibility = state.DetailNativeTitle == "" ? Visibility.Collapsed : Visibility.Visible;
        Known.Visibility = state.DetailKnown ? Visibility.Visible : Visibility.Collapsed;
        Error.Text = state.DetailError == "" ? "" : $"没能取到资料：{state.DetailError}";
        Error.Visibility = state.DetailError == "" ? Visibility.Collapsed : Visibility.Visible;
        if (state.DetailKnown)
        {
            var overview = string.Join("|", state.DetailHasPremiere, state.DetailYear, state.DetailKind, state.DetailMinutes,
                state.DetailEpisodeCount, state.DetailRatingText, state.DetailOnAir);
            if (Changed(ref shownOverview, overview))
            {
                UpdateOverview(state);
            }
        }
        if (state.DetailKnown && Changed(ref shownTags, string.Join("|", state.DetailTags.Select(tag => tag.Name))))
        {
            Tags.Children.Clear();
            foreach (var tag in state.DetailTags)
            {
                Tags.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(14, 4, 14, 4),
                    Background = Brush("ControlFillColorDefaultBrush"),
                    BorderBrush = Brush("ControlStrokeColorDefaultBrush"),
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = tag.Name, Style = Style("CaptionTextBlockStyle") },
                });
            }
        }
        Summary.Text = state.DetailSummary;
        Summary.Visibility = state.DetailSummary == "" ? Visibility.Collapsed : Visibility.Visible;

        Resume.IsEnabled = state.DetailCanResume;
        ResumeText.Text = state.DetailStarted ? "继续" : "播放";
        ResumeFill.Width = 118 * Math.Clamp(state.DetailResumeFraction, 0, 1);
        MarkWatched.IsEnabled = state.DetailCanResume;
        RefreshDetails.IsEnabled = !state.DetailLoading;
        Loading.IsActive = state.DetailLoading;
        Loading.Visibility = state.DetailLoading ? Visibility.Visible : Visibility.Collapsed;
        Rotate.IsChecked = !state.DetailFixed;
        Fixed.IsChecked = state.DetailFixed;
        Switch.IsEnabled = state.DetailCanSwitch;
    }

    /// <summary>概况：年份 · 类别 · 一集多长 · 几话 · 评分，后面是连载中或已完结。</summary>
    private void UpdateOverview(State state)
    {
        Overview.Children.Clear();
        var parts = new List<UIElement>();
        TextBlock Secondary(string text) => new()
        {
            Text = text,
            Foreground = Brush("TextFillColorSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (state.DetailHasPremiere)
        {
            parts.Add(Secondary(state.DetailYear));
        }
        if (state.DetailKind != "")
        {
            parts.Add(Secondary(state.DetailKind));
        }
        if (state.DetailMinutes > 0)
        {
            parts.Add(Secondary($"{state.DetailMinutes} 分钟"));
        }
        parts.Add(Secondary($"{state.DetailEpisodeCount} 话"));
        if (state.DetailRating > 0)
        {
            parts.Add(new TextBlock
            {
                Text = $"★ {state.DetailRatingText}",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush("SystemFillColorCriticalBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                Overview.Children.Add(new TextBlock
                {
                    Text = "·",
                    Foreground = Brush("TextFillColorTertiaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            Overview.Children.Add(parts[i]);
        }
        Overview.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("ControlStrongStrokeColorDefaultBrush"),
            Padding = new Thickness(6, 1, 6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = state.DetailOnAir ? "连载中" : "已完结",
                Style = Style("CaptionTextBlockStyle"),
                Foreground = Brush("TextFillColorSecondaryBrush"),
            },
        });
    }

    /// <summary>背景：剧照清晰显示，海报虚化显示；换图时淡入淡出。</summary>
    private void UpdateBackdrop(State state)
    {
        var backdrop = state.DetailBackdrop.FirstOrDefault();
        BackdropBlur.Visibility = backdrop is { Still: false } ? Visibility.Visible : Visibility.Collapsed;
        var url = backdrop?.Source.Url ?? "";
        if (url == shownBackdrop)
        {
            return;
        }
        shownBackdrop = url;
        var (next, last) = backdropOnA ? (BackdropB, BackdropA) : (BackdropA, BackdropB);
        backdropOnA = !backdropOnA;
        next.Source = url == "" ? null : new BitmapImage(new Uri(url));
        next.Opacity = 1;
        last.Opacity = 0;
    }

    // ——剧集——

    private void UpdateGroups(State state)
    {
        var groups = string.Join("|", state.DetailGroup, state.DetailMainCount, state.DetailSpecialCount, state.DetailExtraCount);
        if (!Changed(ref shownGroups, groups))
        {
            return;
        }
        Groups.Children.Clear();
        void Add(DetailGroup group, string label, long count)
        {
            var on = state.DetailGroup == group;
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = label, FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal },
                        new TextBlock { Text = $"{count}", FontSize = 11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Bottom },
                    },
                },
                Padding = new Thickness(14, 4, 14, 4),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(0),
                // 选中的一组是深色块，没选中的透明。
                Background = on ? Brush("TextFillColorPrimaryBrush") : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Foreground = on ? Brush("TextOnAccentFillColorPrimaryBrush") : Brush("TextFillColorPrimaryBrush"),
            };
            if (on)
            {
                // 指针停在上面、按下时也保持深色块（不然按钮自己的悬停底色会盖掉它）。
                foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" })
                {
                    button.Resources[key] = button.Background;
                }
                foreach (var key in new[] { "ButtonForegroundPointerOver", "ButtonForegroundPressed" })
                {
                    button.Resources[key] = button.Foreground;
                }
            }
            button.Click += (_, _) => engine?.Send(new Command.ShowGroup(group));
            Groups.Children.Add(button);
        }
        Add(DetailGroup.Main, "正片", state.DetailMainCount);
        if (state.DetailSpecialCount > 0)
        {
            Add(DetailGroup.Special, "特别篇", state.DetailSpecialCount);
        }
        if (state.DetailExtraCount > 0)
        {
            Add(DetailGroup.Extra, "OP / ED", state.DetailExtraCount);
        }
    }

    private void UpdateEpisodes(State state)
    {
        if (!state.DetailEpisodes.SequenceEqual(shownEpisodes))
        {
            shownEpisodes = state.DetailEpisodes;
            Episodes.ItemsSource = state.DetailEpisodes.Select(Card).ToList();
        }
        // 引擎说滚到哪一集就滚到哪一集（打开时是“继续”那一集，翻页时是翻到的那一集）。
        if (state.DetailStripSerial != shownStripSerial)
        {
            shownStripSerial = state.DetailStripSerial;
            var index = Array.FindIndex(state.DetailEpisodes, episode => episode.Id == state.DetailStripAt);
            if (index >= 0)
            {
                // 刚换了剧集时剧集条还没排好、滚不到那么远：排好以后再滚一次。
                pendingStrip = index * EpisodeStride;
                ScrollStrip();
            }
        }
    }

    private EpisodeCard Card(DetailEpisode episode)
    {
        var heading = episode.Code != "" ? $"{episode.Code} · {episode.Title}"
            : episode.Number > 0 ? $"第{episode.Number}话 · {episode.Title}"
            : episode.Title;
        var (status, statusBrush) = !episode.Local ? ("未找到", Brush("TextFillColorTertiaryBrush"))
            : episode.Finished ? ("已看完", Brush("TextFillColorSecondaryBrush"))
            : episode.Percent > 0 ? ($"看到 {episode.Percent}%", Brush("AccentTextFillColorPrimaryBrush"))
            : ("本地有", Brush("TextFillColorSecondaryBrush"));
        return new EpisodeCard
        {
            Id = episode.Id,
            Url = episode.Source.Url,
            Local = episode.Local,
            Heading = heading,
            Status = status,
            Thumb = HomeView.Picture(episode.HasThumb ? episode.Thumb : null),
            Percent = episode.Percent,
            IsCurrent = episode.Current,
            IsFinished = episode.Finished,
            HeadingBrush = episode.Local ? Brush("TextFillColorPrimaryBrush") : Brush("TextFillColorTertiaryBrush"),
            StatusBrush = statusBrush,
        };
    }

    /// <summary>要滚到的位置；滚到了为空。</summary>
    private double? pendingStrip;

    private void ScrollStrip()
    {
        if (pendingStrip is not { } offset)
        {
            return;
        }
        var reachable = Math.Max(0, Strip.ExtentWidth - Strip.ViewportWidth);
        Strip.ChangeView(Math.Min(offset, reachable), null, null, false);
        if (offset <= reachable + 1)
        {
            pendingStrip = null;
        }
    }

    /// <summary>剧集条现在最前面的那一集。</summary>
    private long FrontEpisode()
    {
        var index = (int)Math.Round(Strip.HorizontalOffset / EpisodeStride);
        var episodes = state?.DetailEpisodes ?? [];
        return episodes.Length == 0 ? 0 : episodes[Math.Clamp(index, 0, episodes.Length - 1)].Id;
    }

    // ——评论和资料——

    private void UpdateBottom(State state)
    {
        Bottom.Visibility = state.DetailKnown ? Visibility.Visible : Visibility.Collapsed;
        if (!state.DetailKnown)
        {
            return;
        }
        CommentSource.Text = state.DetailCommentSource == "" ? "" : $"{state.DetailCommentSource} · {state.DetailCommentCount} 条";
        if (!state.DetailComments.SequenceEqual(shownComments) || state.DetailCommentsExpanded != shownExpanded)
        {
            shownComments = state.DetailComments;
            shownExpanded = state.DetailCommentsExpanded;
            Comments.ItemsSource = state.DetailComments.Select(Comment).ToList();
        }
        ToggleComments.Visibility = state.DetailCommentsMore || state.DetailCommentsExpanded ? Visibility.Visible : Visibility.Collapsed;
        ToggleComments.Content = state.DetailCommentsExpanded ? "收起 ˄" : "展开全部 ˅";

        var scores = string.Join("|", state.DetailScores.Select(s => s.Site + s.Score))
            + "#" + string.Join("|", state.DetailFacts.Select(f => f.Key + f.Value));
        if (!Changed(ref shownScores, scores))
        {
            return;
        }
        Scores.Children.Clear();
        foreach (var score in state.DetailScores)
        {
            Scores.Children.Add(new TextBlock
            {
                Text = $"{score.Site}：{score.Score}",
                Style = Style("CaptionTextBlockStyle"),
                Foreground = Brush("TextFillColorSecondaryBrush"),
            });
        }
        Facts.Children.Clear();
        foreach (var fact in state.DetailFacts)
        {
            Facts.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = fact.Key, Style = Style("CaptionTextBlockStyle"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                    new TextBlock
                    {
                        Text = fact.Value,
                        Style = Style("CaptionTextBlockStyle"),
                        TextWrapping = TextWrapping.Wrap,
                        MaxLines = 2,
                        MaxWidth = 360,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                },
            });
        }
    }

    /// <summary>一条短评：用户名、打分，正文（没展开时两行），下面一条分隔线。</summary>
    private UIElement Comment(DetailComment comment)
    {
        var top = new Grid();
        top.Children.Add(new TextBlock { Text = comment.User, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (comment.Score > 0)
        {
            top.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = $"{comment.Score}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush("SystemFillColorCriticalBrush") },
                    new TextBlock { Text = "/ 10", Style = Style("CaptionTextBlockStyle"), Foreground = Brush("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Bottom },
                },
            });
        }
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                top,
                new TextBlock
                {
                    Text = comment.Text,
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = shownExpanded ? 0 : 2,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = Brush("TextFillColorSecondaryBrush"),
                },
                new MenuFlyoutSeparator(),
            },
        };
    }

    // ——点击——

    private void Send(Command command) => engine?.Send(command);

    private void OnBack(object sender, RoutedEventArgs e) => Send(new Command.CloseDetails());

    private void OnResume(object sender, RoutedEventArgs e)
    {
        if (state is { DetailCanResume: true })
        {
            Send(new Command.OpenFile(state.DetailResume));
        }
    }

    private void OnMarkWatched(object sender, RoutedEventArgs e) => Send(new Command.MarkWatched());

    private void OnRefresh(object sender, RoutedEventArgs e) => Send(new Command.RefreshDetails());

    private void OnRotate(object sender, RoutedEventArgs e) => Send(new Command.SetBackdropFixed(false));

    private void OnFixed(object sender, RoutedEventArgs e) => Send(new Command.SetBackdropFixed(true));

    private void OnSwitch(object sender, RoutedEventArgs e) => Send(new Command.NextBackdrop());

    private void OnEarlier(object sender, RoutedEventArgs e) => Send(new Command.PageEpisodes(FrontEpisode(), -1));

    private void OnLater(object sender, RoutedEventArgs e) => Send(new Command.PageEpisodes(FrontEpisode(), 1));

    private void OnToggleComments(object sender, RoutedEventArgs e) => Send(new Command.ToggleComments());

    private void OnEpisode(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url } && url != "")
        {
            Send(new Command.OpenFile(new MediaSource(url)));
        }
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private static Style Style(string key) => (Style)Application.Current.Resources[key];
}
