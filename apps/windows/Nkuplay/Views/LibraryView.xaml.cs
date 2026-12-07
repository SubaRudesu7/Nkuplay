using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Views;

/// <summary>海报墙上的一部番。</summary>
public sealed class SeriesCard
{
    public required long Id { get; init; }
    public required string Title { get; init; }
    public ImageSource? Picture { get; init; }
    public Visibility NoPicture => Picture is null ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>“3 集 · 看到第 11 话”。</summary>
    public string Note { get; init; } = "";
    public bool Finished { get; init; }
    public Visibility FinishedBadge => Finished ? Visibility.Visible : Visibility.Collapsed;
    public bool CanFinish => !Finished;
    /// <summary>看完了几分之几的集，0 到 1。</summary>
    public double Progress { get; init; }
    public Visibility ProgressShown => !Finished && Progress > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string ResumeText { get; init; } = "";
    /// <summary>番名和集数那一行的颜色（跟“字体颜色”；番名在按钮里，按钮自己的字色会盖过页面的）。</summary>
    public required Brush TitleBrush { get; init; }
    public required Brush NoteBrush { get; init; }
}

/// <summary>媒体库页：只有海报墙。顶上正中筛选，右边刷新、“⋯”、添加文件夹。</summary>
public sealed partial class LibraryView : UserControl
{
    private static readonly LibraryFilter[] FilterOrder =
        [LibraryFilter.All, LibraryFilter.Watching, LibraryFilter.Unwatched, LibraryFilter.Finished];
    private static readonly LibrarySort[] SortOrder = [LibrarySort.Added, LibrarySort.Name, LibrarySort.Watched];

    /// <summary>海报墙：6 列，列间 28（左右各留 72 在 XAML 里）；海报宽高比 0.707；海报下面的字（两行标题和一行集数）占 70。</summary>
    private const int Columns = 6;
    private const double ColumnGap = 28, PosterRatio = 0.707, TextHeight = 70;

    private EngineHost? engine;
    private MainWindow? window;
    private State? state;
    private Series[] shownSeries = [];
    private bool shownSkeleton;
    private Folder[] shownFolders = [];
    private Series[] shownHidden = [];
    /// <summary>海报墙上的字按哪种字体颜色配的；换了要重建。</summary>
    private FontColor shownInk = FontColor.Auto;
    /// <summary>海报墙一格的宽（按窗口宽度算）。</summary>
    private double cardWidth = 190;
    /// <summary>右键菜单开着的那张海报外面的框。</summary>
    private Border? openRing;

    public LibraryView()
    {
        InitializeComponent();
        // 每格定死宽度：不然长标题按一整行量出来比格子宽，排版会少排一列。
        Wall.ElementPrepared += (_, e) => ((FrameworkElement)e.Element).Width = cardWidth;
        // 格子被回收给别的番用时，右键时的框不能跟过去。
        Wall.ElementClearing += (_, e) =>
        {
            if (e.Element is Grid card && card.Children.OfType<Border>().LastOrDefault(b => !b.IsHitTestVisible) is { } ring)
            {
                ring.Visibility = Visibility.Collapsed;
            }
        };
        // 整页的字色（#1d1d1f，深色是白；跟“字体颜色”）：写在页面根上时还取不到页面自己的资源，所以在这里设。
        Foreground = BackdropInk.Main(Brush("LibText"));
        // 分段控件、排序和文件夹的颜色是在代码里按主题取的，换主题时重建。
        ActualThemeChanged += (_, _) =>
        {
            Foreground = BackdropInk.Main(Brush("LibText"));
            Filters.Children.Clear();
            Sorts.Children.Clear();
            shownFolders = [];
            shownHidden = [];
            // 海报的投影深浅也跟着主题，整墙重建。
            shownSeries = [];
            if (state is not null)
            {
                Update(state);
            }
        };
    }

    internal void Attach(EngineHost engine, MainWindow window)
    {
        this.engine = engine;
        this.window = window;
    }

    internal void Update(State state)
    {
        this.state = state;
        UpdateFilters(state);
        UpdateSorts(state);
        Refresh.IsEnabled = !state.LibraryScanning;
        UpdateFolders(state);
        UpdateHidden(state);

        // 还没有番时说明为什么；第一次扫描时显示骨架图。
        var skeleton = state.SeriesCount == 0 && state.LibraryScanning;
        Message.Text = state.SeriesCount > 0 || skeleton
            ? (state.LibraryShown.Length == 0 ? "这个筛选下没有番。" : "")
            : state.FolderCount == 0
                ? "添加放番剧的文件夹，里面的每部番都会带着海报显示在这里。"
                : "还没有找到番剧，点“刷新”重新扫描文件夹。";
        MessageBox.Visibility = Message.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        // 字体颜色换了：整页字色重配，海报墙重建。
        if (shownInk != BackdropInk.Color)
        {
            shownInk = BackdropInk.Color;
            Foreground = BackdropInk.Main(Brush("LibText"));
            shownSeries = [];
        }
        Message.Foreground = BackdropInk.Sub(Brush("LibSub"));

        if (skeleton)
        {
            if (!shownSkeleton)
            {
                shownSkeleton = true;
                shownSeries = [];
                Wall.ItemTemplate = (DataTemplate)Resources["SkeletonTemplate"];
                Wall.ItemsSource = Enumerable.Range(0, Columns).Select(i => new SeriesCard { Id = i, Title = "", TitleBrush = Brush("LibText"), NoteBrush = Brush("LibSub") }).ToList();
            }
            return;
        }
        if (!shownSkeleton && state.LibraryShown.SequenceEqual(shownSeries))
        {
            return;
        }
        shownSkeleton = false;
        shownSeries = state.LibraryShown;
        Wall.ItemTemplate = (DataTemplate)Resources["SeriesTemplate"];
        var title = BackdropInk.Main(Brush("LibText"));
        var note = BackdropInk.Sub(Brush("LibSub"));
        Wall.ItemsSource = state.LibraryShown.Select(show => new SeriesCard
        {
            Id = show.Id,
            Title = show.Title,
            Picture = HomeView.Picture(show.HasPoster ? show.Poster : null),
            Note = show.Finished ? $"{show.Episodes} 集 · 看完了"
                : show.WatchedUpTo > 0 ? $"{show.Episodes} 集 · 看到第 {show.WatchedUpTo} 话"
                : $"{show.Episodes} 集",
            Finished = show.Finished,
            Progress = show.Bar,
            ResumeText = $"继续第 {show.ResumeNumber} 话",
            TitleBrush = title,
            NoteBrush = note,
        }).ToList();
    }

    // ——顶上的分段控件——

    /// <summary>
    /// 全部、在看、没看、看完，后面灰字是数量；每段最少 96 宽。选中的一段下面垫一块白色（深色是灰色）、带阴影的胶囊，
    /// 字加粗。分段本身没有底色，外面是玻璃胶囊。
    /// </summary>
    private void UpdateFilters(State state)
    {
        var at = Array.IndexOf(FilterOrder, state.LibraryFilter);
        var thumb = Segments(Filters, FilterOrder.Length, 16, 6, 2, ActualTheme == ElementTheme.Dark ? 0.3f : 0.1f);
        Grid.SetColumn(thumb, Math.Max(at, 0));
        for (var i = 0; i < FilterOrder.Length; i++)
        {
            var filter = FilterOrder[i];
            var count = filter switch
            {
                LibraryFilter.Watching => state.CountWatching,
                LibraryFilter.Unwatched => state.CountUnwatched,
                LibraryFilter.Finished => state.CountFinished,
                _ => state.CountAll,
            };
            var button = Filters.Children.OfType<Button>().First(b => Grid.GetColumn(b) == i);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(new TextBlock
            {
                Text = Labels.Of(filter),
                FontSize = 13,
                FontWeight = i == at ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            });
            row.Children.Add(new TextBlock { Text = $"{count}", FontSize = 13, Foreground = Brush("LibCount") });
            button.Content = row;
            AutomationProperties.SetName(button, Labels.Of(filter));
        }
    }

    /// <summary>“⋯”里的排序：灰槽里三格平分，选中的一格白底、一点投影、字加粗。</summary>
    private void UpdateSorts(State state)
    {
        var at = Array.IndexOf(SortOrder, state.LibrarySort);
        var thumb = Segments(Sorts, SortOrder.Length, 4, 2, 1, ActualTheme == ElementTheme.Dark ? 0.3f : 0.12f);
        Grid.SetColumn(thumb, Math.Max(at, 0));
        for (var i = 0; i < SortOrder.Length; i++)
        {
            var button = Sorts.Children.OfType<Button>().First(b => Grid.GetColumn(b) == i);
            button.Content = new TextBlock
            {
                Text = Labels.Of(SortOrder[i]),
                FontSize = 12,
                FontWeight = i == at ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            };
        }
    }

    /// <summary>
    /// 第一次用时在 <paramref name="grid"/> 里摆好 <paramref name="count"/> 段按钮和垫在选中段下面的圆角块，返回那块
    /// （调用方把它挪到选中的那一列）。
    /// </summary>
    private FrameworkElement Segments(Grid grid, int count, double radius, float blur, float offsetY, float opacity)
    {
        if (grid.Children.Count > 0)
        {
            return (FrameworkElement)grid.Children[0];
        }
        var filters = grid == Filters;
        if (filters)
        {
            grid.ColumnDefinitions.Clear();
            for (var i = 0; i < count; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
        }
        var block = new Border
        {
            CornerRadius = new CornerRadius(radius),
            Background = Brush(filters ? "LibSegOn" : "LibSortOn"),
            BorderBrush = Brush("LibSegRim"),
            BorderThickness = new Thickness(filters ? 0.5 : 0),
        };
        var thumb = Shadows.Under(block, blur, offsetY, opacity);
        grid.Children.Add(thumb);
        var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        for (var i = 0; i < count; i++)
        {
            var at = i;
            var button = new Button
            {
                Background = clear,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(radius),
                Padding = filters ? new Thickness(14, 7, 14, 7) : new Thickness(0, 5, 0, 5),
                MinWidth = filters ? 96 : 0,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Foreground = Brush("LibText"),
            };
            // 指针停上去、按下都不变底色：选中与否只看下面那块。
            foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" })
            {
                button.Resources[key] = clear;
            }
            foreach (var key in new[] { "ButtonForegroundPointerOver", "ButtonForegroundPressed" })
            {
                button.Resources[key] = Brush("LibText");
            }
            button.Click += (_, _) => engine?.Send(filters
                ? new Command.SetLibraryFilter(FilterOrder[at])
                : new Command.SetLibrarySort(SortOrder[at]));
            Grid.SetColumn(button, i);
            grid.Children.Add(button);
        }
        return thumb;
    }

    // ——“⋯”里的文件夹——

    /// <summary>加入的文件夹：图标、名字（太长省略）、视频数（扫描时是“正在扫描…”），右边一个小 × 移除。</summary>
    private void UpdateFolders(State state)
    {
        NoFolders.Visibility = state.FolderCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (state.Folders.SequenceEqual(shownFolders))
        {
            return;
        }
        shownFolders = state.Folders;
        Folders.Children.Clear();
        foreach (var folder in state.Folders)
        {
            var remove = new Button
            {
                Content = new FontIcon { Glyph = "", FontSize = 10, Foreground = Brush("LibFlyX") },
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Width = 26,
                Height = 26,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(5),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(remove, "移除");
            AutomationProperties.SetName(remove, "移除");
            remove.Click += (_, _) => engine?.Send(new Command.RemoveFolder(folder.Id));
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(10, 7, 10, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new FontIcon { Glyph = "", FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
            var text = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = folder.Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock
                    {
                        Text = folder.Scanning ? "正在扫描…" : $"{folder.Videos} 个视频",
                        FontSize = 12,
                        Foreground = Brush("LibFlyNote"),
                    },
                },
            };
            Grid.SetColumn(text, 1);
            Grid.SetColumn(remove, 2);
            row.Children.Add(icon);
            row.Children.Add(text);
            row.Children.Add(remove);
            Folders.Children.Add(row);
        }
    }

    // ——已隐藏——

    /// <summary>
    /// 刷新左边的“已隐藏”钮只在有隐藏的番时出现；菜单里每行 46 高：小海报（24×34）、番名和集数、右边蓝字“恢复”。
    /// 最后一部也恢复了就收起菜单。
    /// </summary>
    private void UpdateHidden(State state)
    {
        HiddenBox.Visibility = state.HiddenCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (state.HiddenCount == 0)
        {
            HiddenFlyout.Hide();
        }
        if (state.HiddenSeries.SequenceEqual(shownHidden))
        {
            return;
        }
        shownHidden = state.HiddenSeries;
        HiddenRows.Children.Clear();
        foreach (var show in state.HiddenSeries)
        {
            var row = new Grid { Height = 46, ColumnSpacing = 10, Padding = new Thickness(10, 0, 10, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var picture = HomeView.Picture(show.HasPoster ? show.Poster : null);
            row.Children.Add(new Border
            {
                Width = 24,
                Height = 34,
                CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Center,
                Background = picture is null ? Brush("LibPosterEmpty") : new ImageBrush { ImageSource = picture, Stretch = Stretch.UniformToFill },
                BorderBrush = Brush("LibPosterRim"),
                BorderThickness = new Thickness(0.5),
            });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = show.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = $"{show.Episodes} 集", FontSize = 12, Foreground = Brush("LibFlyNote") });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var accent = Brush("LibLink");
            var restore = new Button
            {
                Content = new TextBlock { Text = "恢复", FontSize = 13 },
                Padding = new Thickness(6, 4, 6, 4),
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Foreground = accent,
                VerticalAlignment = VerticalAlignment.Center,
            };
            restore.Resources["ButtonForegroundPointerOver"] = accent;
            restore.Resources["ButtonForegroundPressed"] = accent;
            AutomationProperties.SetName(restore, $"恢复 {show.Title}");
            var id = show.Id;
            restore.Click += (_, _) => engine?.Send(new Command.RestoreSeries(id));
            Grid.SetColumn(restore, 2);
            row.Children.Add(restore);
            HiddenRows.Children.Add(row);
        }
    }

    // ——海报墙——

    /// <summary>6 列：按海报墙的实际宽度（滚动条会占掉一点）算出格宽，格高是海报高加下面的字。</summary>
    private void OnWallSized(object sender, SizeChangedEventArgs e)
    {
        var width = (e.NewSize.Width - (Columns - 1) * ColumnGap) / Columns;
        if (width <= 0 || Math.Abs(width - 0.5 - cardWidth) < 0.1)
        {
            return;
        }
        // 少半个像素，免得正好卡边时掉成 5 列。
        cardWidth = width - 0.5;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(Wall); i++)
        {
            if (VisualTreeHelper.GetChild(Wall, i) is FrameworkElement card)
            {
                card.Width = cardWidth;
            }
        }
        // 换一个新的排版：旧的会记着第一次量到的格子大小，改了最小格宽也不按新的排。
        // 不用“铺满”：铺满时 WinUI 的排版会少排一列（1280 宽、190 的格子只排 5 列）。格宽已经按 6 列算好了。
        Wall.Layout = new UniformGridLayout
        {
            MinItemWidth = cardWidth,
            MinItemHeight = cardWidth / PosterRatio + TextHeight,
            MinColumnSpacing = ColumnGap,
            MinRowSpacing = 34,
            ItemsStretch = UniformGridLayoutItemsStretch.None,
        };
    }

    /// <summary>一格的宽变了：海报、投影层、圆角矩形和框的高都按 0.707 的宽高比重算（框比海报四周各大 5）。</summary>
    private void OnCardSized(object sender, SizeChangedEventArgs e)
    {
        if (sender is not Grid card || e.NewSize.Width <= 0 || e.PreviousSize.Width == e.NewSize.Width)
        {
            return;
        }
        var height = e.NewSize.Width / PosterRatio;
        foreach (var child in card.Children.OfType<FrameworkElement>())
        {
            switch (child)
            {
                case Button { Content: StackPanel { Children: [Grid picture, ..] } }:
                    picture.Height = height;
                    break;
                case Border { IsHitTestVisible: false } ring:
                    ring.Height = height + 10;
                    break;
                case Button:
                    break;
                default:
                    child.Height = height;
                    child.VerticalAlignment = VerticalAlignment.Top;
                    break;
            }
        }
    }

    /// <summary>骨架的海报也按 0.707 的宽高比。</summary>
    private void OnSkeletonSized(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement picture && e.NewSize.Width > 0 && e.PreviousSize.Width != e.NewSize.Width)
        {
            picture.Height = e.NewSize.Width / PosterRatio;
        }
    }

    /// <summary>
    /// 海报下面垫一层柔和的投影（向下 8、模糊 20，浅色 12%、深色 40%），按圆角 12 的形状：
    /// 第一次显示时在这一格最下面加一个投影层和一块同样大小的圆角矩形。
    /// </summary>
    private void OnCardLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Grid card || card.Children.OfType<Rectangle>().Any())
        {
            return;
        }
        var height = card.ActualWidth > 0 ? card.ActualWidth / PosterRatio : double.NaN;
        var host = new Border { VerticalAlignment = VerticalAlignment.Top, Height = height };
        var round = new Rectangle { RadiusX = 12, RadiusY = 12, Fill = Brush("LibPosterEmpty"), VerticalAlignment = VerticalAlignment.Top, Height = height };
        card.Children.Insert(0, round);
        card.Children.Insert(0, host);
        Shadows.Drop(host, round, 20, 8, ActualTheme == ElementTheme.Dark ? 0.4f : 0.12f);
    }

    /// <summary>右键菜单打开时，那张海报外面一圈强调色的框（离海报 3、粗 2）；关掉时去掉。</summary>
    private void OnMenuOpening(object sender, object e)
    {
        if (sender is FlyoutBase { Target: Button { Parent: Grid card } }
            && card.Children.OfType<Border>().LastOrDefault(b => !b.IsHitTestVisible) is { } ring)
        {
            openRing = ring;
            ring.Visibility = Visibility.Visible;
        }
    }

    private void OnMenuClosed(object sender, object e)
    {
        if (openRing is not null)
        {
            openRing.Visibility = Visibility.Collapsed;
            openRing = null;
        }
    }

    /// <summary>这一页主题字典里的颜色（按现在的深浅色）。</summary>
    private Brush Brush(string key) =>
        Resources.ThemeDictionaries.TryGetValue(ActualTheme == ElementTheme.Dark ? "Default" : "Light", out var theme)
        && ((ResourceDictionary)theme).TryGetValue(key, out var value)
            ? (Brush)value
            : (Brush)Application.Current.Resources[key];

    private void OnShadedLoaded(object sender, RoutedEventArgs e) => BackdropInk.OnShadedLoaded(sender, e);

    private static long IdOf(object sender) => sender is FrameworkElement { Tag: long id } ? id : -1;

    private void OnSeries(object sender, RoutedEventArgs e) => engine?.Send(new Command.OpenSeries(IdOf(sender)));

    private void OnResume(object sender, RoutedEventArgs e) => engine?.Send(new Command.ResumeSeries(IdOf(sender)));

    private void OnFinish(object sender, RoutedEventArgs e) => engine?.Send(new Command.FinishSeries(IdOf(sender)));

    private void OnReidentify(object sender, RoutedEventArgs e) => engine?.Send(new Command.ReidentifySeries(IdOf(sender)));

    private void OnReveal(object sender, RoutedEventArgs e) => engine?.Send(new Command.RevealSeries(IdOf(sender)));

    private void OnHide(object sender, RoutedEventArgs e) => engine?.Send(new Command.HideSeries(IdOf(sender)));

    private void OnRefresh(object sender, RoutedEventArgs e) => engine?.Send(new Command.RefreshLibrary());

    private async void OnOpenFile(object sender, RoutedEventArgs e)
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
}
