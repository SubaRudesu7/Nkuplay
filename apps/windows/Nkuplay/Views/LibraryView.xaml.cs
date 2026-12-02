using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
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
}

/// <summary>媒体库页：只有海报墙。左上筛选，右上刷新、“⋯”、添加文件夹。</summary>
public sealed partial class LibraryView : UserControl
{
    private static readonly LibraryFilter[] FilterOrder =
        [LibraryFilter.All, LibraryFilter.Watching, LibraryFilter.Unwatched, LibraryFilter.Finished];

    private EngineHost? engine;
    private MainWindow? window;
    private Series[] shownSeries = [];
    private bool shownSkeleton;
    private Folder[] shownFolders = [];

    public LibraryView()
    {
        InitializeComponent();
        foreach (var sort in new[] { LibrarySort.Added, LibrarySort.Name, LibrarySort.Watched })
        {
            var button = new ToggleButton
            {
                Content = Labels.Of(sort),
                Style = (Style)Application.Current.Resources["NavPill"],
                Tag = sort,
            };
            button.Click += (_, _) => engine?.Send(new Command.SetLibrarySort(sort));
            Sorts.Children.Add(button);
        }
    }

    internal void Attach(EngineHost engine, MainWindow window)
    {
        this.engine = engine;
        this.window = window;
    }

    internal void Update(State state)
    {
        UpdateFilters(state);
        foreach (var sort in Sorts.Children.OfType<ToggleButton>())
        {
            sort.IsChecked = (LibrarySort)sort.Tag == state.LibrarySort;
        }
        Refresh.IsEnabled = !state.LibraryScanning;
        UpdateFolders(state);

        // 还没有番时说明为什么；第一次扫描时显示骨架图。
        var skeleton = state.SeriesCount == 0 && state.LibraryScanning;
        Message.Text = state.SeriesCount > 0 || skeleton
            ? (state.LibraryShown.Length == 0 ? "这个筛选下没有番。" : "")
            : state.FolderCount == 0
                ? "添加放番剧的文件夹，里面的每部番都会带着海报显示在这里。"
                : "还没有找到番剧，点“刷新”重新扫描文件夹。";
        Message.Visibility = Message.Text == "" ? Visibility.Collapsed : Visibility.Visible;

        if (skeleton)
        {
            if (!shownSkeleton)
            {
                shownSkeleton = true;
                shownSeries = [];
                Wall.ItemTemplate = (DataTemplate)Resources["SkeletonTemplate"];
                Wall.ItemsSource = Enumerable.Range(0, 8).Select(i => new SeriesCard { Id = i, Title = "" }).ToList();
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
        }).ToList();
    }

    /// <summary>全部、在看、没看、看完，后面是数量；选中的是浅色胶囊。</summary>
    private void UpdateFilters(State state)
    {
        if (Filters.Children.Count == 0)
        {
            foreach (var filter in FilterOrder)
            {
                var button = new ToggleButton { Style = (Style)Application.Current.Resources["NavPill"], Tag = filter };
                button.Click += (_, _) => engine?.Send(new Command.SetLibraryFilter(filter));
                Filters.Children.Add(button);
            }
        }
        foreach (var button in Filters.Children.OfType<ToggleButton>())
        {
            var filter = (LibraryFilter)button.Tag;
            var count = filter switch
            {
                LibraryFilter.Watching => state.CountWatching,
                LibraryFilter.Unwatched => state.CountUnwatched,
                LibraryFilter.Finished => state.CountFinished,
                _ => state.CountAll,
            };
            button.Content = $"{Labels.Of(filter)}  {count}";
            button.IsChecked = filter == state.LibraryFilter;
        }
    }

    /// <summary>“⋯”里加入的文件夹：名字、视频数（扫描时是“正在扫描…”），可以移除。</summary>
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
                Content = new FontIcon { Glyph = "", FontSize = 11 },
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(remove, "移除");
            remove.Click += (_, _) => engine?.Send(new Command.RemoveFolder(folder.Id));
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new FontIcon { Glyph = "", FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
            var text = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = folder.Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock
                    {
                        Text = folder.Scanning ? "正在扫描…" : $"{folder.Videos} 个视频",
                        FontSize = 12,
                        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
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
