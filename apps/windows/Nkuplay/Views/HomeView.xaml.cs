using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Views;

/// <summary>
/// 首页：左边大卡轮播本季新番的推荐（剧照打底，没有剧照时是虚化的海报；右下角一张小海报，左下压着暗角的白字是番名、开播日期、
/// 话数、类别和简介，底部正中翻页点；不写推荐理由）；右边两张卡是最近播放的两部，不够两部时空着的放推荐；
/// 下面“观看历史”是最近播放的最多 8 条（4 列 2 行，卡上那两部也在里面），没看过东西但有推荐时放两排占位块。
/// 没有推荐（离线、没凭证、新番列表还没有）时卡上铺虚化的海报（媒体库、继续播放里的），不留空白；什么海报都没有才是一块空的亚克力。
/// </summary>
public sealed partial class HomeView : UserControl
{
    /// <summary>观看历史最多几条：两行铺满。</summary>
    private const int HistoryShown = 8;

    private EngineHost? engine;
    private State? state;

    // 上次显示的，变了才重建（状态每秒都会变，图片重新加载会闪）。
    // 一开始是 null：空卡（“没有内容”的键是空字符串）第一次也要画。
    private string? shownBig, shownTop, shownBottom, shownHistory;
    private bool loaded;

    /// <summary>大卡几部番慢慢轮换。</summary>
    private readonly DispatcherTimer rotate = new() { Interval = TimeSpan.FromSeconds(8) };

    public HomeView()
    {
        InitializeComponent();
        rotate.Tick += (_, _) => engine?.Send(new Command.StepHero(1));
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => OnShownChanged());
        // 卡片和条目的颜色是在代码里按主题取的，换主题时重建。
        ActualThemeChanged += (_, _) =>
        {
            shownBig = shownTop = shownBottom = shownHistory = null;
            if (state is not null)
            {
                Update(state);
            }
        };
    }

    internal void Attach(EngineHost engine, MainWindow window)
    {
        this.engine = engine;
        _ = window;
    }

    internal void Update(State state)
    {
        this.state = state;
        // 第一次显示首页时，挑推荐、准备推荐和最近播放的剧照：有缓存读缓存，没有才去取。
        if (Visibility == Visibility.Visible && !loaded)
        {
            loaded = true;
            engine?.Send(new Command.LoadHome());
        }
        UpdateBig(state);
        UpdateSlot(TopSlot, 0, state, ref shownTop);
        UpdateSlot(BottomSlot, 1, state, ref shownBottom);
        HistoryHeading.Foreground = BackdropInk.Main(Brush("HomeText"));
        UpdateHistory(state);
        var rotating = Visibility == Visibility.Visible && state.HeroDots.Length > 1;
        if (rotating && !rotate.IsEnabled)
        {
            rotate.Start();
        }
        else if (!rotating)
        {
            rotate.Stop();
        }
    }

    private void OnShadedLoaded(object sender, RoutedEventArgs e) => BackdropInk.OnShadedLoaded(sender, e);

    private void OnShownChanged()
    {
        if (Visibility == Visibility.Visible)
        {
            // 换到别的页再回来，从头开始。
            Scroller.ChangeView(null, 0, null, true);
            if (state is not null)
            {
                Update(state);
            }
        }
        else
        {
            rotate.Stop();
        }
    }

    // ——左边大卡——

    /// <summary>
    /// 大卡 880×440、圆角 12（照 home-rec-lib.png）：剧照打底（没有剧照是虚化的海报），下面往上渐隐的暗角；左下的白字（离左 32、离底 44、宽 560）：
    /// 番名 34 号（带一点投影）、“开播日期 · N 话 · 类别”、两行简介；右下角 120×170 的小海报（白描边、投影）；底部正中翻页点（离底边 16）。点开进详情页。
    /// 没有推荐（离线、没凭证、新番列表还没有）时铺一张虚化的海报（媒体库、继续播放里的），都没有才是空卡。
    /// </summary>
    private void UpdateBig(State state)
    {
        var show = state.Hero.FirstOrDefault();
        var fallback = show is null ? FallbackPoster(state, 0) : null;
        var key = show is null
            ? "fallback|" + fallback?.Url
            : string.Join("|", show.AnimeId, show.Title, show.Still.Url, show.HasStill, show.Poster.Url, show.Premiere, show.EpisodeCount,
                show.Kind, show.Summary, string.Join(",", state.HeroDots.Select(dot => dot.On ? "1" : "0")));
        if (key == shownBig)
        {
            return;
        }
        shownBig = key;
        BigSlot.Children.Clear();
        if (show is null)
        {
            BigSlot.Children.Add(fallback is null ? EmptyCard() : PosterCard(fallback, big: true));
            return;
        }

        var content = new Grid();
        Backdrop(content, show);
        content.Children.Add(Shade());

        // 左下的字（照 home-x3.png，直接压在暗角上）：番名、开播日期 · 话数 · 类别、两行简介。
        var text = new StackPanel
        {
            Width = 560,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(32, 0, 0, 44),
        };
        var title = new TextBlock
        {
            Text = show.Title,
            FontFamily = new FontFamily("Segoe UI Variable Display"),
            FontSize = 34,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            CharacterSpacing = -12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = White(0xFF),
        };
        text.Children.Add(Shadows.Under(title, 12, 2, 0.3f));
        var meta = Meta(show);
        if (meta != "")
        {
            text.Children.Add(new TextBlock { Text = meta, Margin = new Thickness(0, 6, 0, 0), FontSize = 13, Foreground = White(0xCC) });
        }
        if (show.Summary != "")
        {
            text.Children.Add(new TextBlock
            {
                Text = show.Summary.Replace("\n", " "),
                Margin = new Thickness(0, 8, 0, 0),
                FontSize = 13,
                LineHeight = 21,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = White(0xD9),
            });
        }
        content.Children.Add(text);

        // 右下角的小海报：白描边、投影。
        if (show.HasPoster)
        {
            content.Children.Add(FramedPoster(show.Poster, big: true));
        }

        // 底部正中的翻页点（离底边 16）：6×6 的半透明白点，正在显示的那个拉长成 18、全白。点了换到那一部。
        if (state.HeroDots.Length > 1)
        {
            var dots = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 16),
            };
            foreach (var dot in state.HeroDots)
            {
                var id = dot.Id;
                var mark = new Border
                {
                    Width = dot.On ? 18 : 6,
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = new SolidColorBrush(dot.On ? Microsoft.UI.Colors.White : Windows.UI.Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)),
                };
                mark.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    engine?.Send(new Command.ShowHero(id));
                    RestartRotation();
                };
                dots.Children.Add(mark);
            }
            content.Children.Add(dots);
        }

        var animeId = show.AnimeId;
        BigSlot.Children.Add(Card(content, () => engine?.Send(new Command.OpenAnime(animeId)), show.Title));
    }

    // ——右边两张卡——

    /// <summary>
    /// 右边第 <paramref name="at"/> 张卡（从 0 数）：有继续播放就放继续播放（照旧）；继续播放不够两部时空着的放推荐
    /// （按先后用 <c>SidePicks</c>）；推荐也没有时铺一张虚化的海报（媒体库、继续播放里的），都没有才是空卡。
    /// </summary>
    private void UpdateSlot(Grid slot, int at, State state, ref string? shown)
    {
        var recent = state.Recents.ElementAtOrDefault(at);
        if (recent is not null)
        {
            UpdateRecentCard(slot, recent, ref shown);
            return;
        }
        var pick = state.SidePicks.ElementAtOrDefault(at - state.Recents.Length);
        UpdatePickCard(slot, pick, pick is null ? FallbackPoster(state, 1 + at) : null, ref shown);
    }

    /// <summary>
    /// 最近播放的一部：剧照（没有用离开时那一帧）打底，下面往上渐隐的暗角；底部的白字（离左右 18、离底 16）：
    /// “今天 20:00”（带历史图标）、番名 17 号、“第N话 · 集名 · 看到 32%”；有进度的在卡片最下沿画一条 4 高的白色进度。点了接着播。
    /// 剧照和那一帧都没有（只有海报）时，和推荐的小卡一样：海报虚化当底，右边放整张海报，字让出海报。
    /// </summary>
    private void UpdateRecentCard(Grid slot, Recent recent, ref string? shown)
    {
        var key = string.Join("|", "recent", recent.Source.Url, recent.Title, recent.Episode, recent.When, recent.Percent, recent.Backdrop.Url,
            recent.HasBackdrop, recent.Sharp);
        if (key == shown)
        {
            return;
        }
        shown = key;
        slot.Children.Clear();

        var content = new Grid();
        var blurred = recent.HasBackdrop && !recent.Sharp && recent.HasPoster;
        if (recent.HasBackdrop)
        {
            content.Children.Add(new Image { Source = new BitmapImage(new Uri(recent.Backdrop.Url)), Stretch = Stretch.UniformToFill });
        }
        if (blurred)
        {
            content.Children.Add(new Border { IsHitTestVisible = false, Background = (Brush)Resources["HomeBlur"] });
        }
        content.Children.Add(Shade());
        if (blurred)
        {
            content.Children.Add(FramedPoster(recent.Poster, big: false));
        }
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(18, 0, blurred ? 160 : 18, 16),
        };
        if (recent.When != "")
        {
            var when = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            when.Children.Add(new FontIcon { Glyph = "\uE81C", FontSize = 12, Foreground = White(0xCC) });
            when.Children.Add(new TextBlock { Text = recent.When, FontSize = 12, Foreground = White(0xCC) });
            text.Children.Add(when);
        }
        text.Children.Add(new TextBlock
        {
            Text = recent.Title,
            Margin = new Thickness(0, 3, 0, 0),
            FontSize = 17,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = White(0xFF),
        });
        var note = Note(recent, withName: true);
        if (recent.Percent > 0 && !recent.Finished)
        {
            note += $" · 看到 {recent.Percent}%";
        }
        text.Children.Add(new TextBlock
        {
            Text = note,
            Margin = new Thickness(0, 2, 0, 0),
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = White(0xCC),
        });
        content.Children.Add(text);
        // 有进度（没看完）的在卡片最下沿画一条：30% 的白槽里一段白色。
        if (recent.Percent > 0 && !recent.Finished)
        {
            var fraction = Math.Clamp(recent.Percent / 100.0, 0, 1);
            var bar = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Bottom, Background = White(0x4D) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
            bar.Children.Add(new Border { Background = White(0xFF) });
            content.Children.Add(bar);
        }

        var source = recent.Source;
        slot.Children.Add(Card(content, () => engine?.Send(new Command.OpenFile(source)), recent.Title));
    }

    /// <summary>
    /// 推荐的一部（照 home-rec-new.png，和最近播放的卡一样大）：剧照打底，下面往上渐隐的暗角；底部的白字（离左右 18、离底 16）：
    /// 番名 17 号、“开播日期 · N 话 · 类别”。没有剧照时海报虚化当底，右边放整张海报（126×176，离右、离上 18，淡白描边、投影），
    /// 字让出海报（离右 160）。不写推荐理由。点开进详情页。没有推荐时铺 <paramref name="fallback"/> 那张虚化的海报，它也没有才是空卡。
    /// </summary>
    private void UpdatePickCard(Grid slot, HomeShow? show, MediaSource? fallback, ref string? shown)
    {
        var key = show is null
            ? "fallback|" + fallback?.Url
            : string.Join("|", "pick", show.AnimeId, show.Title, show.Still.Url, show.HasStill, show.Poster.Url, Meta(show));
        if (key == shown)
        {
            return;
        }
        shown = key;
        slot.Children.Clear();
        if (show is null)
        {
            slot.Children.Add(fallback is null ? EmptyCard() : PosterCard(fallback, big: false));
            return;
        }

        var content = new Grid();
        Backdrop(content, show);
        content.Children.Add(Shade());
        var beside = !show.HasStill && show.HasPoster;
        if (beside)
        {
            content.Children.Add(FramedPoster(show.Poster, big: false));
        }
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(18, 0, beside ? 160 : 18, 16),
        };
        text.Children.Add(new TextBlock
        {
            Text = show.Title,
            FontSize = 17,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = White(0xFF),
        });
        var meta = Meta(show);
        if (meta != "")
        {
            text.Children.Add(new TextBlock
            {
                Text = meta,
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = White(0xCC),
            });
        }
        content.Children.Add(text);

        var animeId = show.AnimeId;
        slot.Children.Add(Card(content, () => engine?.Send(new Command.OpenAnime(animeId)), show.Title));
    }

    // ——观看历史——

    /// <summary>
    /// 最近播放的，从最近的一部起（右边两张卡上的也在里面），最多 8 条：竖海报 84×118（看了一部分底边有进度，看完的右下角有勾）、番名（最多两行）、
    /// “第N话 · 今天 19:40”。指针停上去整条浅灰底，右边出现“⋯”：标记为看完、删除（只从首页拿掉）。
    /// 还没看过东西、但有推荐时（不是离线、没凭证那种什么都没有）放两排占位块（照 home-rec-new.png）。
    /// </summary>
    private void UpdateHistory(State state)
    {
        var items = state.Recents.Take(HistoryShown).ToList();
        var placeholders = items.Count == 0 && state.Hero.Length > 0;
        // 字体颜色换了也要重建（条目的字色跟它）。
        var key = placeholders
            ? "placeholders"
            : BackdropInk.Color + "#" + string.Join("#", items.Select(recent => string.Join("|", recent.Id, recent.Source.Url, recent.Title,
                recent.Episode, recent.When, recent.Percent, recent.Finished, recent.Poster.Url, recent.Shot.Url)));
        if (key == shownHistory)
        {
            return;
        }
        shownHistory = key;
        History.Children.Clear();
        History.RowDefinitions.Clear();
        if (placeholders)
        {
            for (var i = 0; i < HistoryShown; i++)
            {
                if (i % 4 == 0)
                {
                    History.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                var block = Placeholder();
                Grid.SetRow(block, i / 4);
                Grid.SetColumn(block, i % 4);
                History.Children.Add(block);
            }
            return;
        }
        for (var row = 0; row < (items.Count + 3) / 4; row++)
        {
            History.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        for (var i = 0; i < items.Count; i++)
        {
            var item = HistoryItem(items[i]);
            Grid.SetRow(item, i / 4);
            Grid.SetColumn(item, i % 4);
            History.Children.Add(item);
        }
    }

    private FrameworkElement HistoryItem(Recent recent)
    {
        var picture = recent.HasPoster ? recent.Poster : recent.HasShot ? recent.Shot : null;
        var poster = new Grid { Width = 84, Height = 118, CornerRadius = new CornerRadius(8), Background = Brush("HomeCardEmpty") };
        if (picture is not null)
        {
            poster.Children.Add(new Image { Source = new BitmapImage(new Uri(picture.Url)), Stretch = Stretch.UniformToFill });
        }
        if (recent.Finished)
        {
            // 看完了：右下角一个深色圆底的勾。
            poster.Children.Add(new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 5, 5),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x8C, 0, 0, 0)),
                Child = new FontIcon { Glyph = "", FontSize = 9, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) },
            });
        }
        else if (recent.Percent > 0)
        {
            // 看了一部分：海报底边离边 6 的一条细进度。
            var bar = Progress(recent.Percent / 100.0, 3, 1.5, VerticalAlignment.Bottom);
            bar.Margin = new Thickness(6, 0, 6, 6);
            ((Grid)bar).Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));
            poster.Children.Add(bar);
        }
        poster.Children.Add(new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0.5), BorderBrush = Brush("HomeCardRim") });
        var framed = Shadows.Under(new Border { Width = 84, Height = 118, CornerRadius = new CornerRadius(8), Background = Brush("HomeCardEmpty") }, 12, 4, 0.1f);
        framed.Children.Add(poster);

        // 番名和下面一行压在页面底上：颜色跟“字体颜色”，垫着光或阴影。
        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(BackdropInk.Shade(new TextBlock
        {
            Text = recent.Title,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            LineHeight = 19,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = BackdropInk.Main(Brush("HomeText")),
        }));
        var note = Note(recent, withName: false);
        if (recent.When != "")
        {
            note += $" · {recent.When}";
        }
        text.Children.Add(BackdropInk.Shade(new TextBlock { Text = note, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = BackdropInk.Sub(Brush("HomeSub")) }));

        // 右边的“⋯”：指针停在这一条上才出现。
        var more = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(0),
            Background = Brush("HomeMore"),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new FontIcon { Glyph = "", FontSize = 13 },
            // 不悬停时不占位：名字可以用满整行（效果图里也是悬停时才出现）。
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(more, "更多");
        var id = recent.Id;
        // 整条：往外扩 8，指针停上去浅灰底、圆角 12；菜单开着时也保持。点了接着播。
        var item = new Border
        {
            Margin = new Thickness(-8),
            Padding = new Thickness(8),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        // 菜单：点“⋯”往下弹、和按钮右对齐；在这一条上右键，在指针处弹。内容一样。
        var menuOpen = false;
        MenuFlyout Menu(FlyoutPlacementMode placement)
        {
            var menu = new MenuFlyout
            {
                Placement = placement,
                MenuFlyoutPresenterStyle = (Style)Resources["HomeMenu"],
            };
            var finish = new MenuFlyoutItem
            {
                Text = "标记为看完",
                Style = (Style)Resources["HomeMenuItem"],
                Icon = new FontIcon { Glyph = "\uE73E" },
                IsEnabled = !recent.Finished,
            };
            finish.Click += (_, _) => engine?.Send(new Command.FinishRecent(id));
            var remove = new MenuFlyoutItem
            {
                Text = "删除",
                Style = (Style)Resources["HomeMenuItem"],
                Icon = new FontIcon { Glyph = "\uE74D", Foreground = Brush("HomeDanger") },
                Foreground = Brush("HomeDanger"),
            };
            remove.Click += (_, _) => engine?.Send(new Command.HideRecent(id));
            menu.Items.Add(finish);
            menu.Items.Add(new MenuFlyoutSeparator { Padding = new Thickness(4, 5, 4, 5) });
            menu.Items.Add(remove);
            menu.Opened += (_, _) => menuOpen = true;
            menu.Closed += (_, _) =>
            {
                menuOpen = false;
                Hover(false);
            };
            return menu;
        }
        more.Flyout = Menu(FlyoutPlacementMode.BottomEdgeAlignedRight);

        var row = new Grid { ColumnSpacing = 14 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 1);
        Grid.SetColumn(more, 2);
        row.Children.Add(framed);
        row.Children.Add(text);
        row.Children.Add(more);

        item.Child = row;
        void Hover(bool on)
        {
            item.Background = on ? Brush("HomeHover") : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            more.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        item.PointerEntered += (_, _) => Hover(true);
        item.PointerExited += (_, _) => Hover(menuOpen);
        // 右键：普通的框挂 ContextFlyout 不会自己弹，自己在指针处弹。
        var context = Menu(FlyoutPlacementMode.BottomEdgeAlignedLeft);
        item.RightTapped += (_, e) =>
        {
            e.Handled = true;
            Hover(true);
            context.ShowAt(item, e.GetPosition(item));
        };
        var source = recent.Source;
        item.Tapped += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject origin && IsInside(origin, more))
            {
                return;
            }
            engine?.Send(new Command.OpenFile(source));
        };
        AutomationProperties.SetName(item, recent.Title);
        return item;
    }

    /// <summary>
    /// 观看历史的占位块（照 home-rec-new.png）：84×118 的海报形块（一圈淡边），右边两道字条（高 12、圆角 6，宽是这一格剩下的 72% 和 46%，
    /// 隔 9），不放字。
    /// </summary>
    private FrameworkElement Placeholder()
    {
        var row = new Grid { ColumnSpacing = 14 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new Border
        {
            Width = 84,
            Height = 118,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("HomePlaceholderRim"),
            Background = Brush("HomePlaceholder"),
        });
        var bars = new StackPanel { Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
        bars.Children.Add(Bar(0.72));
        bars.Children.Add(Bar(0.46));
        Grid.SetColumn(bars, 1);
        row.Children.Add(bars);
        return row;

        FrameworkElement Bar(double share)
        {
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
            line.Children.Add(new Border { Height = 12, CornerRadius = new CornerRadius(6), Background = Brush("HomePlaceholderBar") });
            return line;
        }
    }

    // ——共用——

    /// <summary>
    /// 推荐卡的底：有剧照铺剧照；没有时铺海报，上面盖一层亚克力当虚化（效果图里是海报 blur 36、压暗一点）；都没有就露出卡的底色。
    /// </summary>
    private void Backdrop(Grid content, HomeShow show)
    {
        if (show.HasStill)
        {
            content.Children.Add(new Image { Source = new BitmapImage(new Uri(show.Still.Url)), Stretch = Stretch.UniformToFill });
        }
        else if (show.HasPoster)
        {
            content.Children.Add(new Image { Source = new BitmapImage(new Uri(show.Poster.Url)), Stretch = Stretch.UniformToFill });
            content.Children.Add(new Border { IsHitTestVisible = false, Background = (Brush)Resources["HomeBlur"] });
        }
    }

    /// <summary>推荐的“开播日期 · N 话 · 类别”，不知道的不写。</summary>
    private static string Meta(HomeShow show) => string.Join(" · ", new[]
    {
        show.Premiere,
        show.EpisodeCount > 0 ? $"{show.EpisodeCount} 话" : "",
        show.Kind,
    }.Where(part => part != ""));

    /// <summary>“第N话 · 集名”（集名只在 <paramref name="withName"/> 时加），没认出的是“本地文件”。</summary>
    private static string Note(Recent recent, bool withName)
    {
        if (recent.Part == "")
        {
            return recent.Episode == "" ? "本地文件" : recent.Episode;
        }
        var name = recent.Episode.StartsWith(recent.Part) ? recent.Episode[recent.Part.Length..].Trim() : "";
        return withName && name != "" ? $"{recent.Part} · {name}" : recent.Part;
    }

    /// <summary>一条进度：灰槽里一段强调色，<paramref name="fraction"/> 是 0 到 1。</summary>
    private FrameworkElement Progress(double fraction, double height, double radius, VerticalAlignment align)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        var bar = new Grid
        {
            Height = height,
            VerticalAlignment = align,
            CornerRadius = new CornerRadius(radius),
            Background = Brush("HomeTrack"),
        };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
        bar.Children.Add(new Border { Background = Brush("HomeBar"), CornerRadius = new CornerRadius(radius) });
        return bar;
    }

    /// <summary>卡上压字的暗角：从底边 60% 的黑往上渐隐，到卡高的 55% 处没有。</summary>
    private static Border Shade() => new()
    {
        IsHitTestVisible = false,
        Background = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 1),
            EndPoint = new Windows.Foundation.Point(0, 0),
            GradientStops =
            {
                new GradientStop { Color = Windows.UI.Color.FromArgb(0x99, 0, 0, 0), Offset = 0 },
                new GradientStop { Color = Windows.UI.Color.FromArgb(0, 0, 0, 0), Offset = 0.55 },
            },
        },
    };

    /// <summary>卡上的白字：<paramref name="alpha"/> 是不透明度（0xCC 即 80%）。</summary>
    private static SolidColorBrush White(byte alpha) => new(Windows.UI.Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF));

    /// <summary>一张卡：圆角 12，一圈半像素细边，下面一层柔和的投影；点了做 <paramref name="open"/>（为空时点了没反应）。</summary>
    private FrameworkElement Card(Grid content, Action? open, string name)
    {
        content.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(0.5), BorderBrush = Brush("HomeCardRim") });
        var card = new Border { CornerRadius = new CornerRadius(12), Background = Brush("HomeCardEmpty"), Child = content };
        if (open is not null)
        {
            card.Tapped += (_, _) => open();
        }
        if (name != "")
        {
            AutomationProperties.SetName(card, name);
        }
        return Shadows.Under(card, 20, 8, ActualTheme == ElementTheme.Dark ? 0.4f : 0.12f);
    }

    /// <summary>
    /// 卡上的整张海报：<paramref name="big"/> 时是大卡右下角的小海报（120×170，离右、离底 28，白描边、投影），
    /// 否则是小卡右边的海报（126×176，离右、离上 18，淡白描边、投影）。
    /// </summary>
    private static FrameworkElement FramedPoster(MediaSource poster, bool big)
    {
        var picture = new Border
        {
            Width = big ? 120 : 126,
            Height = big ? 170 : 176,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(big ? 2 : 1),
            BorderBrush = White(big ? (byte)0xD9 : (byte)0x4D),
            Background = new ImageBrush { ImageSource = new BitmapImage(new Uri(poster.Url)), Stretch = Stretch.UniformToFill },
        };
        var framed = Shadows.Under(picture, 20, 8, big ? 0.35f : 0.3f);
        framed.HorizontalAlignment = HorizontalAlignment.Right;
        framed.VerticalAlignment = big ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        framed.Margin = big ? new Thickness(0, 0, 28, 28) : new Thickness(0, 18, 18, 0);
        return framed;
    }

    /// <summary>
    /// 没有推荐时（离线、没凭证、新番列表还没有）卡上铺的海报：媒体库、继续播放里有海报的番依次用，第 <paramref name="at"/> 张
    /// （大卡用 0，右边两张用 1、2），不重复；不够时为空。
    /// </summary>
    private static MediaSource? FallbackPoster(State state, int at) =>
        state.Series.Where(series => series.HasPoster).Select(series => series.Poster)
            .Concat(state.Recents.Where(recent => recent.HasPoster).Select(recent => recent.Poster))
            .DistinctBy(poster => poster.Url)
            .ElementAtOrDefault(at);

    /// <summary>
    /// 没有推荐时的卡（用户 12-19：没抓到东西时不要空白）：海报虚化铺满，再放整张海报（位置同 <see cref="FramedPoster"/>）；不写字，点了没反应。
    /// </summary>
    private FrameworkElement PosterCard(MediaSource poster, bool big)
    {
        var content = new Grid();
        content.Children.Add(new Image { Source = new BitmapImage(new Uri(poster.Url)), Stretch = Stretch.UniformToFill });
        content.Children.Add(new Border { IsHitTestVisible = false, Background = (Brush)Resources["HomeBlur"] });
        content.Children.Add(FramedPoster(poster, big));
        return Card(content, null, "");
    }

    /// <summary>没有内容的卡：一块空的亚克力，一圈淡边、很淡的投影，什么也不放。</summary>
    private FrameworkElement EmptyCard()
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("HomeEmptyRim"),
            Background = Brush("HomeGlass"),
        };
        return Shadows.Under(card, 16, 4, 0.06f);
    }

    private void RestartRotation()
    {
        if (rotate.IsEnabled)
        {
            rotate.Stop();
            rotate.Start();
        }
    }

    private static bool IsInside(DependencyObject element, DependencyObject container)
    {
        for (var at = element; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at == container)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>这一页主题字典里的颜色（按现在的深浅色）。</summary>
    private Brush Brush(string key) =>
        Resources.ThemeDictionaries.TryGetValue(ActualTheme == ElementTheme.Dark ? "Default" : "Light", out var theme)
        && ((ResourceDictionary)theme).TryGetValue(key, out var value)
            ? (Brush)value
            : (Brush)Application.Current.Resources[key];

    internal static ImageSource? Picture(MediaSource? source) =>
        source is null || source.Url == "" ? null : new BitmapImage(new Uri(source.Url));
}
