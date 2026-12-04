using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Views;

/// <summary>播放页面板的一页。前六页在顶上，后三页是弹幕页的下一层。</summary>
internal enum PanelTab
{
    Danmaku,
    Subtitle,
    Picture,
    Play,
    Episodes,
    Info,
    DanmakuList,
    DanmakuSource,
    Blocked,
}

/// <summary>
/// 播放页右下角的面板：弹幕样式、字幕轨、画面比例和超分、快进步长、选集、播放信息。
/// 改的都是设置（和设置页是同一份），控件和状态的来回见 <see cref="Binder"/>。
/// </summary>
public sealed partial class PlayerPanel : UserControl
{
    private static readonly (PanelTab Tab, string Name)[] TopTabs =
    [
        (PanelTab.Danmaku, "弹幕"),
        (PanelTab.Subtitle, "字幕"),
        (PanelTab.Picture, "画面"),
        (PanelTab.Play, "播放"),
        (PanelTab.Episodes, "选集"),
        (PanelTab.Info, "信息"),
    ];

    private static readonly string[] SubtitleTypes = [".ass", ".ssa", ".srt", ".vtt", ".sup", ".sub"];
    private static readonly string[] DanmakuTypes = [".xml", ".json"];

    private readonly Binder binder = new();
    private readonly Dictionary<PanelTab, FrameworkElement> pages = [];
    private MainWindow? window;
    private long opened = -1;
    /// <summary>弹幕列表里搜的字；停一下再搜，免得每敲一个字都搜。</summary>
    private readonly DispatcherTimer search = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private TextBox? query;
    /// <summary>选集里正在播放的那一行；打开选集时滚到它。</summary>
    private FrameworkElement? currentEpisode;

    internal PanelTab Tab { get; private set; } = PanelTab.Danmaku;

    /// <summary>点了关闭。</summary>
    internal event Action? CloseRequested;

    public PlayerPanel()
    {
        InitializeComponent();
        foreach (var (tab, name) in TopTabs)
        {
            var button = new ToggleButton
            {
                Content = name,
                Style = Ui.Style("NavPill"),
                FontSize = 13,
                MinHeight = 28,
                Padding = new Thickness(10, 3, 10, 3),
                Tag = tab,
                AllowFocusOnInteraction = false,
            };
            AutomationProperties.SetName(button, "面板 " + name);
            button.Click += (_, _) => Show(tab);
            Tabs.Children.Add(button);
        }
        search.Tick += (_, _) =>
        {
            search.Stop();
            binder.Send(new Command.ListDanmaku(query?.Text ?? ""));
        };
    }

    internal void Attach(EngineHost engine, MainWindow window)
    {
        binder.Engine = engine;
        this.window = window;
    }

    internal void Update(State state)
    {
        binder.Update(state);
        // 换了一个视频：开着的字幕、信息、弹幕列表重新读一遍。
        if (state.Opened != opened)
        {
            opened = state.Opened;
            if (Visibility == Visibility.Visible)
            {
                Load(Tab);
            }
        }
    }

    /// <summary>换到一页（面板打开时也用它）。</summary>
    internal void Show(PanelTab tab)
    {
        Tab = tab;
        var sub = tab is PanelTab.DanmakuList or PanelTab.DanmakuSource or PanelTab.Blocked;
        TabsHeader.Visibility = sub ? Visibility.Collapsed : Visibility.Visible;
        SubHeader.Visibility = sub ? Visibility.Visible : Visibility.Collapsed;
        SubTitle.Text = tab switch
        {
            PanelTab.DanmakuList => "弹幕列表",
            PanelTab.DanmakuSource => "来源",
            _ => "屏蔽词",
        };
        foreach (var button in Tabs.Children.OfType<ToggleButton>())
        {
            button.IsChecked = (PanelTab)button.Tag == tab;
        }
        if (!pages.TryGetValue(tab, out var page))
        {
            page = Build(tab);
            pages[tab] = page;
        }
        Body.Content = page;
        Scroller.ChangeView(null, 0, null, true);
        if (tab == PanelTab.Episodes)
        {
            ScrollToCurrent();
        }
        Load(tab);
    }

    /// <summary>等排好版再把正在播放的那一集滚到中间。</summary>
    private void ScrollToCurrent() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        currentEpisode?.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = false }));

    /// <summary>有的页打开时要向引擎要一下内容。</summary>
    private void Load(PanelTab tab)
    {
        switch (tab)
        {
            case PanelTab.Subtitle or PanelTab.Info:
                binder.Send(new Command.LoadInfo());
                break;
            case PanelTab.DanmakuList:
                binder.Send(new Command.ListDanmaku(query?.Text ?? ""));
                break;
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void OnSubBack(object sender, RoutedEventArgs e) => Show(PanelTab.Danmaku);

    private void Send(Command command) => binder.Send(command);

    private FrameworkElement Build(PanelTab tab) => tab switch
    {
        PanelTab.Danmaku => BuildDanmaku(),
        PanelTab.Subtitle => BuildSubtitles(),
        PanelTab.Picture => BuildPicture(),
        PanelTab.Play => BuildPlay(),
        PanelTab.Episodes => BuildEpisodes(),
        PanelTab.Info => BuildInfo(),
        PanelTab.DanmakuList => BuildDanmakuList(),
        PanelTab.DanmakuSource => BuildSource(),
        _ => BuildBlocked(),
    };

    // ——零件——

    private static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (var child in children)
        {
            stack.Children.Add(child);
        }
        return stack;
    }

    private static Grid Line(string label, UIElement? right) => Ui.Row(label, right, 44, 0);

    private static Border Divider()
    {
        var line = Ui.Divider();
        line.Margin = new Thickness(0, 4, 0, 4);
        return line;
    }

    /// <summary>一整行点进去的按钮：左边名字，右边灰字和“›”。</summary>
    private Button Link(string label, TextBlock note, Action act)
    {
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { note, Ui.Glyph("", 11) },
        };
        var button = new Button { Style = Ui.Style("RowButton"), Content = Line(label, right), AllowFocusOnInteraction = false };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => act();
        return button;
    }

    private static Button IconButton(string glyph, string tip, Action act, double size = 28)
    {
        var button = new Button
        {
            Style = Ui.Style("RowButton"),
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Ui.Glyph(glyph, 12),
            AllowFocusOnInteraction = false,
        };
        ToolTipService.SetToolTip(button, tip);
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => act();
        return button;
    }

    /// <summary>选一个文件（字幕、弹幕文件），选好了交给引擎。</summary>
    private async void Pick(string[] types, Func<MediaSource, Command> make)
    {
        if (window is not null && await window.PickFileAsync(types) is { } path)
        {
            Send(make(uniffi.nkuplay_ffi.NkuplayFfiMethods.FileSource(path)));
        }
    }

    /// <summary>列表在内容变了时才重建（按 <paramref name="key"/> 比）。</summary>
    private void Rebuild(Panel host, Func<State, string> key, Action<State, Panel> fill)
    {
        string? shown = null;
        binder.OnUpdate(state =>
        {
            var now = key(state);
            if (now == shown)
            {
                return;
            }
            shown = now;
            host.Children.Clear();
            fill(state, host);
        });
    }

    // ——弹幕——

    private FrameworkElement BuildDanmaku()
    {
        Grid Slider(Amount amount, Func<State, double> get)
        {
            var row = Line(Labels.Of(amount), binder.Slider(amount, get, 170, 52));
            return row;
        }

        var shift = new TextBlock { Width = 56, FontSize = 13, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        binder.OnUpdate(state => shift.Text = state.DanmakuShiftText);
        var stepper = new Border
        {
            Style = Ui.Style("SegmentTrack"),
            Padding = new Thickness(2),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    IconButton("", "提前 0.5 秒", () => Send(new Command.NudgeShift(-0.5))),
                    shift,
                    IconButton("", "推后 0.5 秒", () => Send(new Command.NudgeShift(0.5))),
                },
            },
        };

        var blockedText = new TextBlock { FontSize = 13 };
        binder.OnUpdate(state => blockedText.Text = $"{state.BlockedCount} 个");
        var blocked = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Ui.Glyph("", 12), blockedText } },
            Padding = new Thickness(10, 3, 10, 3),
            HorizontalAlignment = HorizontalAlignment.Right,
            AllowFocusOnInteraction = false,
        };
        AutomationProperties.SetName(blocked, "编辑屏蔽词");
        blocked.Click += (_, _) => Show(PanelTab.Blocked);

        var count = Ui.Secondary("");
        var source = Ui.Secondary("");
        binder.OnUpdate(state =>
        {
            count.Text = $"{state.DanmakuCount:N0} 条";
            source.Text = state.DanmakuFromFile ? "本地文件" : "弹弹play";
        });

        return Stack(
            Slider(Amount.Opacity, s => s.DOpacity),
            Slider(Amount.Size, s => s.DSize),
            Slider(Amount.ScrollTime, s => s.DSeconds),
            Slider(Amount.Area, s => s.DArea),
            Divider(),
            Line("类型", SettingsView.DanmakuKinds(binder)),
            Line(Labels.Of(Toggle.Merge), binder.Switch(Toggle.Merge, s => s.DMerge)),
            Divider(),
            Line("时间偏移", stepper),
            Line("屏蔽词", blocked),
            Divider(),
            Link("弹幕列表", count, () => Show(PanelTab.DanmakuList)),
            Link("来源", source, () => Show(PanelTab.DanmakuSource)));
    }

    private FrameworkElement BuildBlocked()
    {
        var words = SettingsView.BlockedWords(binder, 380);
        words.Margin = new Thickness(0, 10, 0, 10);
        return words;
    }

    /// <summary>弹幕列表：现在附近的弹幕，或搜到的；每条可以屏蔽。</summary>
    private FrameworkElement BuildDanmakuList()
    {
        query = new TextBox { PlaceholderText = "搜索弹幕", Margin = new Thickness(0, 10, 0, 6) };
        query.TextChanged += (_, _) =>
        {
            search.Stop();
            search.Start();
        };
        var lines = new StackPanel();
        Rebuild(lines, s => string.Join("\n", s.DanmakuLines.Select(l => $"{l.Id}|{l.Now}")), (state, host) =>
        {
            if (state.DanmakuLines.Length == 0)
            {
                host.Children.Add(new Grid { Height = 48, Children = { Ui.Secondary("没有弹幕。") } });
            }
            foreach (var line in state.DanmakuLines)
            {
                var id = line.Id;
                var row = new Grid { Height = 32, ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = Ui.Text(line.Text, 13, line.Now);
                var block = IconButton("", "屏蔽这条", () => Send(new Command.BlockLine(id)));
                Grid.SetColumn(text, 1);
                Grid.SetColumn(block, 2);
                row.Children.Add(Ui.Secondary(line.Time, 12));
                row.Children.Add(text);
                row.Children.Add(block);
                host.Children.Add(row);
            }
        });
        return Stack(query, lines);
    }

    /// <summary>来源：弹弹play 或本地文件；换一集（手动匹配）、重新获取、加载弹幕文件。</summary>
    private FrameworkElement BuildSource()
    {
        Grid Choice(bool file)
        {
            var check = Ui.Glyph("", 13);
            var name = Ui.Text(file ? "本地文件" : "弹弹play");
            var note = Ui.Secondary("", 12);
            var count = Ui.Secondary("", 12);
            binder.OnUpdate(state =>
            {
                var used = state.DanmakuFromFile == file;
                check.Opacity = used ? 1 : 0;
                count.Text = used ? $"{state.DanmakuCount:N0} 条" : "";
                note.Text = file
                    ? (state.DanmakuFromFile ? state.DanmakuSource : "")
                    : (state.DanmakuMatched ? $"{state.DanmakuAnime} · {state.DanmakuEpisode}" : Labels.Of(state.Danmaku));
                note.Visibility = note.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            });
            var row = new Grid { Height = 56, ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, note } };
            Grid.SetColumn(texts, 1);
            Grid.SetColumn(count, 2);
            row.Children.Add(check);
            row.Children.Add(texts);
            row.Children.Add(count);
            return row;
        }

        Button Action(string text, string glyph, Action act)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (glyph != "")
            {
                content.Children.Add(Ui.Glyph(glyph, 12));
            }
            content.Children.Add(new TextBlock { Text = text, FontSize = 13 });
            var button = new Button
            {
                Content = content,
                Padding = new Thickness(12, 3, 12, 3),
                HorizontalAlignment = HorizontalAlignment.Right,
                AllowFocusOnInteraction = false,
            };
            AutomationProperties.SetName(button, text);
            button.Click += (_, _) => act();
            return button;
        }

        return Stack(
            Choice(false),
            Choice(true),
            Divider(),
            Line("识别结果不对", Action("换一集", "", () => Send(new Command.OpenMatch()))),
            Line("重新获取弹幕", Action("获取", "", () => Send(new Command.RefetchDanmaku()))),
            Line("加载弹幕文件", Action("选择", "", () => Pick(DanmakuTypes, file => new Command.LoadDanmakuFile(file)))));
    }

    // ——字幕——

    /// <summary>字幕页：上面加载本地字幕文件，下面是视频里的字幕轨（和导入过的），点一条就换成它。</summary>
    private FrameworkElement BuildSubtitles()
    {
        var import = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { Ui.Glyph("", 14), new TextBlock { Text = "加载本地字幕文件" } },
            },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = 40,
            Margin = new Thickness(0, 8, 0, 0),
            AllowFocusOnInteraction = false,
        };
        import.Click += (_, _) => Pick(SubtitleTypes, file => new Command.AddSubtitle(file));
        var heading = new Grid
        {
            Height = 40,
            Children = { new TextBlock { Text = "内嵌字幕", FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) } },
        };
        var tracks = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 8) };
        Rebuild(tracks, s => string.Join("\n", s.Subtitles.Select(t => $"{t.Id}|{t.Name}|{t.On}")), (state, host) =>
        {
            if (state.SubtitleCount == 0)
            {
                host.Children.Add(new Grid { Height = 48, Children = { Ui.Secondary("这个视频没有字幕。") } });
            }
            foreach (var track in state.Subtitles)
            {
                var id = track.Id;
                var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(10, 7, 10, 7) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var mark = Ui.Glyph(track.On ? "" : "", 14);
                mark.VerticalAlignment = VerticalAlignment.Center;
                var texts = new StackPanel
                {
                    Spacing = 1,
                    Children = { Ui.Text(track.Name, 13, track.On), Ui.Secondary(track.Note, 12) },
                };
                Grid.SetColumn(texts, 1);
                row.Children.Add(mark);
                row.Children.Add(texts);
                var button = new Button { Style = Ui.Style("RowButton"), CornerRadius = new CornerRadius(6), Content = row, AllowFocusOnInteraction = false };
                button.Click += (_, _) => Send(new Command.SelectSubtitle(id));
                host.Children.Add(track.On ? new Border { Style = Ui.Style("SelectedRow"), Child = button } : button);
            }
        });
        return Stack(import, heading, tracks);
    }

    // ——画面、播放——

    private FrameworkElement BuildPicture()
    {
        var stack = new StackPanel { Spacing = 8, Padding = new Thickness(0, 10, 0, 12) };
        stack.Children.Add(Ui.Secondary("比例", 12));
        stack.Children.Add(binder.Chips(Enum.GetValues<Aspect>(), Labels.Of, s => s.Aspect, a => new Command.SetAspect(a)));
        stack.Children.Add(Ui.Secondary("Anime4K 超分", 12));
        stack.Children.Add(binder.Chips(Enum.GetValues<Upscale>(), Labels.Of, s => s.Upscale, u => new Command.SetUpscale(u)));
        return stack;
    }

    private FrameworkElement BuildPlay()
    {
        Grid Choices(string label, FrameworkElement chips)
        {
            chips.HorizontalAlignment = HorizontalAlignment.Right;
            return Line(label, chips);
        }
        // 面板只有 380 宽，放五个会挤出一行，这里不给“30 秒”（设置页里还能选）。
        var steps = Enum.GetValues<SeekStep>().Where(step => step != SeekStep.Thirty).ToArray();
        return Stack(
            Choices("快进快退", binder.Chips(steps, Labels.Of, s => s.SeekChoice, v => new Command.SetSeekStep(v))),
            Choices("长按快进", binder.Chips(Enum.GetValues<HoldRate>(), Labels.Of, s => s.HoldChoice, v => new Command.SetHoldRate(v))));
    }

    // ——选集、信息——

    /// <summary>选集：这部番在媒体库里的每一集。正在播放的一行灰底；本地没有的变淡、点不了。</summary>
    private FrameworkElement BuildEpisodes()
    {
        var list = new StackPanel { Spacing = 4, Padding = new Thickness(0, 6, 0, 6) };
        Rebuild(list, s => string.Join("\n", s.Episodes.Select(e => $"{e.Id}|{e.Current}|{e.Note}|{e.Bar:0.00}|{e.HasThumb}")), (state, host) =>
        {
            currentEpisode = null;
            if (state.EpisodeCount == 0)
            {
                host.Children.Add(new Grid { Height = 60, Children = { Ui.Secondary("这个视频不在媒体库里。", 14) } });
            }
            foreach (var episode in state.Episodes)
            {
                var id = episode.Id;
                var thumb = new Grid { Width = 112, Height = 63, CornerRadius = new CornerRadius(6) };
                thumb.Children.Add(new Border { Style = Ui.Style("SegmentTrack"), CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Stretch });
                if (episode.HasThumb)
                {
                    thumb.Children.Add(new Image { Source = HomeView.Picture(episode.Thumb), Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill });
                }
                if (episode.Bar > 0)
                {
                    thumb.Children.Add(new ProgressBar { Value = episode.Bar * 100, Maximum = 100, VerticalAlignment = VerticalAlignment.Bottom });
                }
                var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(Ui.Text(episode.Code, 13, true));
                if (episode.Title != "")
                {
                    texts.Children.Add(Ui.Text(episode.Title, 13));
                }
                if (episode.Note != "")
                {
                    texts.Children.Add(episode.Current
                        ? new TextBlock { Text = episode.Note, Style = Ui.Style("AccentText") }
                        : Ui.Secondary(episode.Note, 12));
                }
                var row = new Grid { ColumnSpacing = 14, Padding = new Thickness(6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(texts, 1);
                row.Children.Add(thumb);
                row.Children.Add(texts);
                var button = new Button
                {
                    Style = Ui.Style("RowButton"),
                    CornerRadius = new CornerRadius(6),
                    Content = row,
                    IsEnabled = episode.Local || episode.Current,
                    Opacity = episode.Local || episode.Current ? 1 : 0.45,
                    AllowFocusOnInteraction = false,
                };
                AutomationProperties.SetName(button, episode.Code);
                button.Click += (_, _) => Send(new Command.PlayEpisode(id));
                FrameworkElement item = episode.Current ? new Border { Style = Ui.Style("SelectedRow"), Child = button } : button;
                if (episode.Current)
                {
                    currentEpisode = item;
                }
                host.Children.Add(item);
            }
        });
        return list;
    }

    /// <summary>信息：编码信息，打开这一页时读一次。</summary>
    private FrameworkElement BuildInfo()
    {
        var list = new StackPanel { Spacing = 10, Padding = new Thickness(0, 10, 0, 10) };
        Rebuild(list, s => string.Join("\n", s.Info.Select(r => $"{r.Key}={r.Value}")), (state, host) =>
        {
            foreach (var row in state.Info)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var key = Ui.Secondary(row.Key);
                key.VerticalAlignment = VerticalAlignment.Top;
                var value = new TextBlock
                {
                    Text = row.Value,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                };
                Grid.SetColumn(value, 1);
                grid.Children.Add(key);
                grid.Children.Add(value);
                host.Children.Add(grid);
            }
        });
        return list;
    }
}
