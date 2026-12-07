using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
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
/// 往下是横幅和剧集条；评论、评分、制作信息在“资料”对话框里。
/// </summary>
public sealed partial class DetailsView : UserControl
{
    /// <summary>一集缩略图的宽度加间距：剧集条按它算滚到第几集。</summary>
    private const double EpisodeStride = 292 + 22;

    private EngineHost? engine;
    private State? state;
    private DetailEpisode[] shownEpisodes = [];
    private long shownStripSerial = -1;
    private string shownBackdrop = "";
    private bool backdropOnA = true;
    /// <summary>资料对话框开着。</summary>
    private bool infoOpen;
    /// <summary>资料对话框正在看哪一页：0 简介、1 评论、2 评分。</summary>
    private int infoPage;
    private State? infoState;
    private readonly DispatcherTimer rotate = new() { Interval = TimeSpan.FromSeconds(8) };
    /// <summary>上次照着建的内容：状态每秒都会变，没变的部分不重建。</summary>
    private string shownOverview = "", shownTags = "", shownGroups = "", shownInfo = "";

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

    /// <summary>点的那一集有几个版本（几个字幕组）：主窗口先弹选择版本的小窗口，选了再放。</summary>
    internal event Action<DetailVersions>? VersionsRequested;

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
            shownOverview = shownTags = shownGroups = shownInfo = "";
            ShowInfo(false);
        }
        UpdateBanner(state);
        UpdateBackdrop(state);
        UpdateGroups(state);
        UpdateEpisodes(state);
        UpdateInfo(state);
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

    // ——资料对话框——

    /// <summary>资料对话框开着时，Esc 先关它；关了返回真。</summary>
    internal bool CloseInfo()
    {
        if (!infoOpen)
        {
            return false;
        }
        ShowInfo(false);
        return true;
    }

    private void ShowInfo(bool open)
    {
        infoOpen = open;
        if (open)
        {
            // 每次打开都从简介页开始。
            ShowInfoPage(0);
        }
        InfoLayer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        // 开着时“资料”圆钮是黑底白图标。
        InfoButton.Background = open ? Brush("InfoOnBack") : null;
        InfoButton.Foreground = open ? Brush("InfoOnFore") : null;
        if (!open)
        {
            InfoButton.ClearValue(Control.BackgroundProperty);
            InfoButton.ClearValue(Control.ForegroundProperty);
        }
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed", "ButtonForegroundPointerOver", "ButtonForegroundPressed" })
        {
            if (open)
            {
                InfoButton.Resources[key] = key.Contains("Background") ? InfoButton.Background : InfoButton.Foreground;
            }
            else
            {
                InfoButton.Resources.Remove(key);
            }
        }
    }

    /// <summary>对话框“简介”页：官方海报、作品名、日文名、完整简介，下面制作信息。</summary>
    private void UpdateInfo(State state)
    {
        var info = string.Join("|", state.DetailTitle, state.DetailNativeTitle, state.DetailSummary, state.DetailPoster.Url,
            state.DetailCommentCount, state.DetailCommentSource, state.DetailRatingText,
            string.Join("#", state.DetailFacts.Select(f => f.Key + "=" + f.Value)),
            string.Join("#", state.DetailComments.Select(c => $"{c.User}={c.Score}={c.Text}")),
            string.Join("#", state.DetailScores.Select(s => s.Site + "=" + string.Join(",", s.Rows.Select(r => r.Label + r.Text)))));
        if (!Changed(ref shownInfo, info))
        {
            return;
        }
        infoState = state;
        InfoTitle.Text = state.DetailTitle;
        InfoNative.Text = state.DetailNativeTitle;
        InfoNative.Visibility = state.DetailNativeTitle == "" ? Visibility.Collapsed : Visibility.Visible;
        InfoSummary.Text = state.DetailSummary;
        InfoPoster.Background = state.DetailHasPoster && state.DetailPoster.Url != ""
            ? new ImageBrush { Stretch = Stretch.UniformToFill, ImageSource = new BitmapImage(new Uri(state.DetailPoster.Url)) }
            : Brush("InfoRule");
        if (InfoPosterCell.Children.Count == 1)
        {
            var host = new Border();
            InfoPosterCell.Children.Insert(0, host);
            Shadows.Drop(host, InfoPoster, 18, 6, 0.2f);
        }
        UpdateFacts(state);
        UpdateComments(state);
        UpdateScores(state);
        ShowInfoPage(infoPage);
    }

    /// <summary>换到第几页：左边分页、右边标题（评论页后面跟着来源）和内容跟着换。</summary>
    private void ShowInfoPage(int page)
    {
        infoPage = page;
        IntroPage.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        CommentsPage.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        ScoresPage.Visibility = page == 2 ? Visibility.Visible : Visibility.Collapsed;
        InfoHead.Text = page switch { 1 => "评论", 2 => "评分", _ => "简介" };
        var note = page == 1 ? infoState?.DetailCommentSource ?? "" : "";
        // 来源和标题之间隔 8 像素：16 号字的半角空格（en space）。
        InfoHeadGap.Text = note == "" ? "" : " ";
        InfoHeadNote.Text = note;
        UpdateTabs();
    }

    /// <summary>左边的分页，点哪页看哪页。</summary>
    private void UpdateTabs()
    {
        InfoTabs.Children.Clear();
        void Add(string label, string count, int page)
        {
            var on = page == infoPage;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 14,
                FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = Brush(on ? "InfoStrong" : "InfoText"),
            });
            if (count != "")
            {
                row.Children.Add(new TextBlock { Text = count, FontSize = 12, Foreground = Brush("InfoCount"), VerticalAlignment = VerticalAlignment.Center });
            }
            var tab = new Border
            {
                Height = 36,
                Padding = new Thickness(14, 0, 14, 0),
                CornerRadius = new CornerRadius(18),
                // 没选中的也要有透明底，才点得到。
                Background = on ? Brush("InfoTabOn") : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Child = row,
            };
            tab.Tapped += (_, _) => ShowInfoPage(page);
            InfoTabs.Children.Add(on ? Shadows.Under(tab, 3, 1, 0.08f) : tab);
        }
        var comments = infoState?.DetailCommentCount ?? 0;
        Add("简介", "", 0);
        Add("评论", comments > 0 ? $"{comments}" : "", 1);
        Add("评分", "", 2);
    }

    /// <summary>评论页：名字和打分（没打分的不写）一行，下面全文；条与条之间一条淡线。</summary>
    private void UpdateComments(State state)
    {
        InfoComments.Children.Clear();
        foreach (var comment in state.DetailComments)
        {
            var who = new Grid();
            who.Children.Add(new TextBlock
            {
                Text = comment.User,
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush("InfoStrong"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 60, 0),
            });
            if (comment.Score > 0)
            {
                var score = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right };
                score.Inlines.Add(new Run
                {
                    Text = $"{comment.Score}",
                    FontSize = 14,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = Brush("InfoScore"),
                });
                score.Inlines.Add(new Run { Text = " / 10", FontSize = 11.5, Foreground = Brush("InfoCount") });
                who.Children.Add(score);
            }
            var item = new StackPanel
            {
                Padding = new Thickness(0, 12, 0, 12),
                BorderBrush = Brush("InfoRule"),
                BorderThickness = new Thickness(0, InfoComments.Children.Count == 0 ? 0 : 1, 0, 0),
            };
            item.Children.Add(who);
            item.Children.Add(new TextBlock
            {
                // 行高 22 的行框已经把字往下放了，和名字之间不再加边距（效果图是 6 像素加 1.7 倍行高）。
                Text = comment.Text,
                FontSize = 13,
                LineHeight = 22,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("InfoValue"),
            });
            InfoComments.Children.Add(item);
        }
    }

    /// <summary>评分页：综合分（没有就不写），下面各站一组，每项说明、一根条（满 10 分是整根）和分数。</summary>
    private void UpdateScores(State state)
    {
        InfoTotalValue.Text = state.DetailRating > 0 ? state.DetailRatingText : "";
        InfoTotal.Visibility = state.DetailRating > 0 ? Visibility.Visible : Visibility.Collapsed;
        InfoSites.Children.Clear();
        foreach (var site in state.DetailScores)
        {
            var group = new StackPanel
            {
                Padding = new Thickness(0, 14, 0, 4),
                BorderBrush = Brush("InfoRule"),
                BorderThickness = new Thickness(0, 1, 0, 0),
            };
            group.Children.Add(new TextBlock
            {
                Text = site.Site,
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush("InfoStrong"),
                Margin = new Thickness(0, 0, 0, 6),
            });
            foreach (var score in site.Rows)
            {
                var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 6, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
                row.Children.Add(new TextBlock
                {
                    Text = score.Label,
                    FontSize = 13,
                    Foreground = Brush("InfoValue"),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                var value = Math.Clamp(score.Value, 0, 10);
                var bar = new Grid
                {
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = Brush("InfoRule"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(value, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10 - value, GridUnitType.Star) });
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Brush("InfoScore") });
                Grid.SetColumn(bar, 1);
                row.Children.Add(bar);
                var text = new TextBlock
                {
                    Text = score.Text,
                    FontSize = 15,
                    FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    Foreground = Brush("InfoStrong"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(text, 2);
                row.Children.Add(text);
                group.Children.Add(row);
            }
            InfoSites.Children.Add(group);
        }
    }

    /// <summary>制作信息：短的两列排，长的各占一整行；每项下面一条淡线。</summary>
    private void UpdateFacts(State state)
    {
        InfoFacts.Children.Clear();
        InfoFacts.RowDefinitions.Clear();
        var row = 0;
        var column = 0;
        foreach (var fact in state.DetailFacts)
        {
            var wide = fact.Value.Length > 20;
            if (wide && column == 1)
            {
                row++;
                column = 0;
            }
            InfoFacts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var line = new Grid
            {
                ColumnSpacing = 12,
                Padding = new Thickness(0, 6, 0, 6),
                BorderBrush = Brush("InfoRowRule"),
                BorderThickness = new Thickness(0, 0, 0, 1),
            };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.Children.Add(new TextBlock { Text = fact.Key, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush("InfoStrong") });
            var value = new TextBlock
            {
                Text = fact.Value,
                FontSize = 13,
                Foreground = Brush("InfoValue"),
                TextWrapping = wide ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(value, 1);
            line.Children.Add(value);
            Grid.SetRow(line, row);
            Grid.SetColumn(line, column);
            Grid.SetColumnSpan(line, wide ? 2 : 1);
            InfoFacts.Children.Add(line);
            if (wide || column == 1)
            {
                row++;
                column = 0;
            }
            else
            {
                column = 1;
            }
        }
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

    private void OnInfo(object sender, RoutedEventArgs e) => ShowInfo(!infoOpen);

    private void OnInfoClose(object sender, RoutedEventArgs e) => ShowInfo(false);

    private void OnInfoMask(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => ShowInfo(false);

    private void OnEpisode(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string url } || url == "")
        {
            return;
        }
        // 这一集有几个版本时先选版本（定稿 dup-1.png），× 就不放。
        var versions = state?.DetailVersions.FirstOrDefault(episode => episode.Options.Any(option => option.Source.Url == url));
        if (versions is not null && VersionsRequested is not null)
        {
            VersionsRequested(versions);
            return;
        }
        Send(new Command.OpenFile(new MediaSource(url)));
    }

    /// <summary>先找这一页自己的（资料对话框的颜色分深浅），再找应用的。</summary>
    private Brush Brush(string key) => Resources.ThemeDictionaries.TryGetValue(ActualTheme == ElementTheme.Dark ? "Default" : "Light", out var theme)
        && theme is ResourceDictionary dictionary && dictionary.TryGetValue(key, out var own)
        ? (Brush)own
        : (Brush)Application.Current.Resources[key];

    private static Style Style(string key) => (Style)Application.Current.Resources[key];
}
