using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;
using Windows.System;
using Windows.UI.Core;
using Page = uniffi.nkuplay_protocol.Page;

namespace Nkuplay.Views;

/// <summary>设置页左边的分类。</summary>
internal enum SettingsTab
{
    Look,
    Play,
    Picture,
    Danmaku,
    Keys,
    Network,
    About,
}

/// <summary>
/// 设置页：盖满窗口，左边分类，右边一组组的行（行高 48，不写说明文字）。
/// 设置都存在引擎里，这里的控件改了就发命令，状态回来再显示（见 <see cref="Binder"/>）。
/// </summary>
public sealed partial class SettingsView : UserControl
{
    private static readonly (SettingsTab Tab, string Name, string Glyph)[] TabList =
    [
        (SettingsTab.Look, "外观", ""),
        (SettingsTab.Play, "播放", ""),
        (SettingsTab.Picture, "画面", ""),
        (SettingsTab.Danmaku, "弹幕", ""),
        (SettingsTab.Keys, "快捷键", ""),
        (SettingsTab.Network, "网络", ""),
        (SettingsTab.About, "关于", ""),
    ];

    private readonly Binder binder = new();
    private readonly Dictionary<SettingsTab, FrameworkElement> pages = [];
    private SettingsTab tab = SettingsTab.Look;

    /// <summary>正在录哪个操作的快捷键，和那个按钮。</summary>
    private (KeyAction Action, Button Button)? recording;

    /// <summary>点了返回（或按 Esc）。</summary>
    internal event Action? CloseRequested;

    /// <summary>选一张图片（主窗口给的文件选择器）；没选时为空。</summary>
    internal Func<Task<string?>>? PickImage { get; set; }

    public SettingsView()
    {
        InitializeComponent();
        foreach (var (each, name, glyph) in TabList)
        {
            var button = new ToggleButton
            {
                Style = Ui.Style("SideTab"),
                Tag = each,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    Children = { Ui.Glyph(glyph, 16), new TextBlock { Text = name } },
                },
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) => Show(each);
            Tabs.Children.Add(button);
        }
        Show(SettingsTab.Look);
    }

    /// <summary>拖动窗口用的区域：顶上那一行空着的地方。</summary>
    internal FrameworkElement DragRegion => DragArea;

    internal void Attach(EngineHost engine) => binder.Engine = engine;

    internal void Update(State state) => binder.Update(state);

    /// <summary>打开设置页时：回到第一类。</summary>
    internal void Reset()
    {
        StopRecording();
        Show(SettingsTab.Look);
    }

    private void Show(SettingsTab each)
    {
        StopRecording();
        tab = each;
        foreach (var button in Tabs.Children.OfType<ToggleButton>())
        {
            button.IsChecked = (SettingsTab)button.Tag == tab;
            ((TextBlock)((StackPanel)button.Content).Children[1]).FontWeight =
                button.IsChecked == true ? FontWeights.SemiBold : FontWeights.Normal;
        }
        if (!pages.TryGetValue(tab, out var page))
        {
            page = Build(tab);
            pages[tab] = page;
        }
        Body.Children.Clear();
        Body.Children.Add(page);
        // 快捷键三列，比别的页宽。
        Body.Width = tab == SettingsTab.Keys ? 1113 + 56 : 860 + 56;
        Scroller.ChangeView(null, 0, null, true);
    }

    private void OnBack(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void Send(Command command) => binder.Send(command);

    private FrameworkElement Build(SettingsTab each) => each switch
    {
        SettingsTab.Look => BuildLook(),
        SettingsTab.Play => BuildPlay(),
        SettingsTab.Picture => BuildPicture(),
        SettingsTab.Danmaku => BuildDanmaku(),
        SettingsTab.Keys => BuildKeys(),
        SettingsTab.Network => BuildNetwork(),
        _ => BuildAbout(),
    };

    // ——零件——

    private static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel { Spacing = 8 };
        foreach (var child in children)
        {
            stack.Children.Add(child);
        }
        return stack;
    }

    /// <summary>一页的大标题；能恢复默认的右边有按钮。</summary>
    private Grid Heading(string title, Section? section = null)
    {
        var grid = new Grid { Height = 40 };
        grid.Children.Add(new TextBlock { Text = title, FontSize = 28, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        if (section is { } reset)
        {
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { Ui.Glyph("", 12), new TextBlock { Text = "恢复默认", FontSize = 13 } },
                },
                Padding = new Thickness(10, 4, 10, 4),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "恢复默认");
            button.Click += (_, _) => Send(new Command.ResetSection(reset));
            grid.Children.Add(button);
        }
        return grid;
    }

    private Grid ToggleRow(Toggle toggle, Func<State, bool> get) => Ui.Row(Labels.Of(toggle), binder.Switch(toggle, get));

    private Grid SliderRow(Amount amount, Func<State, double> get) => Ui.Row(Labels.Of(amount), binder.Slider(amount, get, 220));

    // ——外观——

    private FrameworkElement BuildLook()
    {
        var language = new ComboBox
        {
            Width = 160,
            HorizontalAlignment = HorizontalAlignment.Right,
            Items = { "简体中文" },
            SelectedIndex = 0,
            IsEnabled = false,
        };
        ToolTipService.SetToolTip(language, "现在只有简体中文");
        return Stack(
            Heading("外观"),
            Ui.Section("界面"),
            Ui.Card(
                Ui.Row("主题", binder.Segmented(Enum.GetValues<Appearance>(), Labels.Of, s => s.Appearance, a => new Command.SetAppearance(a))),
                Ui.Row("背景", BackgroundButton()),
                Ui.Row("字体颜色", FontColorButton()),
                Ui.Row("语言", language),
                Ui.Row("启动时打开", binder.Combo(Enum.GetValues<Page>(), Labels.Of, s => s.StartPage, p => new Command.SetStartPage(p), 160))),
            Ui.Section("顶栏"),
            Ui.Card(NavPreview(), NavList()));
    }

    /// <summary>
    /// 首页、媒体库、新番时间表的背景（定稿 design/player/s-bg.png、s-bg-open.png）：按钮写现在的“默认”或“自定义”，
    /// 点开往下弹、和按钮右对齐的菜单，选中的那项淡强调色底。“自定义”选一张图（已经是自定义时再选是换一张）。
    /// 以后的预设背景排在两项中间。
    /// </summary>
    private Button BackgroundButton()
    {
        var (button, label) = MenuButton("背景");
        var custom = false;
        binder.OnUpdate(state =>
        {
            custom = state.Background != "";
            label.Text = custom ? "自定义" : "默认";
        });
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        var plain = MenuItem("默认", () => Send(new Command.ClearBackground()));
        var mine = MenuItem("自定义", async () =>
        {
            if (PickImage is not null && await PickImage() is { } path)
            {
                Send(new Command.SetBackground(uniffi.nkuplay_ffi.NkuplayFfiMethods.FileSource(path)));
            }
        });
        menu.Items.Add(plain);
        menu.Items.Add(mine);
        // 选中的那项淡强调色底。
        menu.Opening += (_, _) =>
        {
            plain.Background = custom ? null : Chosen();
            mine.Background = custom ? Chosen() : null;
        };
        button.Flyout = menu;
        return button;
    }

    /// <summary>
    /// 字体颜色（定稿 design/player/s-fontcolor.png、s-fontcolor-open.png）：和“背景”一样的按钮和往下弹的纯文字菜单，
    /// 默认 / 黑色 / 白色。管直接压在页面底上的字，玻璃胶囊里的字不变。
    /// </summary>
    private Button FontColorButton()
    {
        var (button, label) = MenuButton("字体颜色");
        var current = FontColor.Auto;
        binder.OnUpdate(state =>
        {
            current = state.FontColor;
            label.Text = Labels.Of(current);
        });
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        var items = Enum.GetValues<FontColor>()
            .Select(color => (color, item: MenuItem(Labels.Of(color), () => Send(new Command.SetFontColor(color)))))
            .ToList();
        foreach (var (_, item) in items)
        {
            menu.Items.Add(item);
        }
        menu.Opening += (_, _) =>
        {
            foreach (var (color, item) in items)
            {
                item.Background = color == current ? Chosen() : null;
            }
        };
        button.Flyout = menu;
        return button;
    }

    /// <summary>右边一个写着现在选了什么、带“⌄”的按钮（“背景”“字体颜色”），点开是往下弹的菜单。</summary>
    private static (Button Button, TextBlock Label) MenuButton(string name)
    {
        var label = new TextBlock { Text = "默认", FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 14,
                Children = { label, Ui.Glyph("", 11) },
            },
            Height = 32,
            Padding = new Thickness(12, 0, 10, 0),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
        return (button, label);
    }

    /// <summary>菜单里选中的那项的淡强调色底。</summary>
    private static Microsoft.UI.Xaml.Media.SolidColorBrush Chosen() =>
        new(Windows.UI.Color.FromArgb(0x1F, 0x00, 0x5F, 0xB8));

    /// <summary>背景菜单里的一项：36 高的纯文字。</summary>
    private static MenuFlyoutItem MenuItem(string text, Action click)
    {
        var item = new MenuFlyoutItem
        {
            Text = text,
            Height = 36,
            MinWidth = 96,
            Padding = new Thickness(14, 0, 14, 0),
            CornerRadius = new CornerRadius(5),
            FontSize = 13,
        };
        item.Click += (_, _) => click();
        return item;
    }

    /// <summary>顶栏的样子：按现在的顺序，开着的页面，第一页像是选中的。</summary>
    private FrameworkElement NavPreview()
    {
        var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(16, 0, 0, 0) };
        var shown = "";
        binder.OnUpdate(state =>
        {
            var key = string.Join(",", state.NavShown.Select(item => item.Page));
            if (key == shown)
            {
                return;
            }
            shown = key;
            pills.Children.Clear();
            foreach (var item in state.NavShown)
            {
                pills.Children.Add(new ToggleButton
                {
                    Content = Labels.Of(item.Page),
                    Style = Ui.Style("NavPill"),
                    IsChecked = pills.Children.Count == 0,
                });
            }
        });
        return new Border
        {
            Style = Ui.Style("Ground"),
            Height = 52,
            Padding = new Thickness(16, 0, 16, 0),
            CornerRadius = new CornerRadius(8, 8, 0, 0),
            IsHitTestVisible = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { new TextBlock { Text = "Nkuplay", FontSize = 16, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center }, pills },
            },
        };
    }

    /// <summary>顶栏的页面：拖左边的把手换顺序，右边开关显示不显示。</summary>
    private FrameworkElement NavList()
    {
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            CanDragItems = true,
            CanReorderItems = true,
            AllowDrop = true,
            ItemContainerStyle = new Style(typeof(ListViewItem))
            {
                Setters =
                {
                    new Setter(PaddingProperty, new Thickness(0)),
                    new Setter(MinHeightProperty, 0.0),
                    new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                },
            },
        };
        var switches = new Dictionary<Page, ToggleSwitch>();
        var shown = "";
        Page? dragged = null;
        list.DragItemsStarting += (_, e) => dragged = (Page)((FrameworkElement)e.Items[0]).Tag;
        list.DragItemsCompleted += (_, e) =>
        {
            if (dragged is not { } page || binder.State is not { } state)
            {
                return;
            }
            dragged = null;
            var from = Array.FindIndex(state.Nav, item => item.Page == page);
            var to = list.Items.Cast<FrameworkElement>().ToList().FindIndex(row => (Page)row.Tag == page);
            if (from >= 0 && to >= 0 && from != to)
            {
                Send(new Command.MovePage(from, to));
            }
        };
        binder.OnUpdate(state =>
        {
            var key = string.Join(",", state.Nav.Select(item => item.Page));
            if (key != shown)
            {
                shown = key;
                list.Items.Clear();
                switches.Clear();
                foreach (var item in state.Nav)
                {
                    var page = item.Page;
                    var toggle = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, Width = 44 };
                    toggle.Toggled += (_, _) =>
                    {
                        if (binder.State is { } now && now.Nav.FirstOrDefault(n => n.Page == page)?.On != toggle.IsOn)
                        {
                            Send(new Command.ShowPage(page, toggle.IsOn));
                        }
                    };
                    switches[page] = toggle;
                    var row = new Grid { Height = 48, Padding = new Thickness(16, 0, 16, 0), Tag = page, ColumnSpacing = 14 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var grip = Ui.Glyph("", 14);
                    grip.Opacity = 0.6;
                    var label = Ui.Text(Labels.Of(page));
                    Grid.SetColumn(label, 1);
                    Grid.SetColumn(toggle, 2);
                    row.Children.Add(grip);
                    row.Children.Add(label);
                    row.Children.Add(toggle);
                    // 每一行上面一条分隔线（第一行上面是顶栏的样子）。
                    var divider = Ui.Divider();
                    divider.VerticalAlignment = VerticalAlignment.Top;
                    Grid.SetColumnSpan(divider, 3);
                    divider.Margin = new Thickness(-16, 0, -16, 0);
                    row.Children.Add(divider);
                    list.Items.Add(row);
                }
            }
            foreach (var item in state.Nav)
            {
                if (switches.TryGetValue(item.Page, out var toggle))
                {
                    toggle.IsOn = item.On;
                }
            }
        });
        return list;
    }

    // ——播放——

    private FrameworkElement BuildPlay() => Stack(
        Heading("播放", Section.Play),
        Ui.Section("开始"),
        Ui.Card(
            ToggleRow(Toggle.Resume, s => s.Resume),
            ToggleRow(Toggle.AutoFullscreen, s => s.AutoFullscreen)),
        Ui.Section("播完以后"),
        Ui.Card(
            Ui.Row("播完一集", binder.Segmented(Enum.GetValues<AfterEnd>(), Labels.Of, s => s.AfterEnd, a => new Command.SetAfterEnd(a))),
            SliderRow(Amount.Countdown, s => s.Countdown)),
        Ui.Section("片头片尾"),
        Ui.Card(
            Ui.Row("跳过片头片尾", binder.Segmented(Enum.GetValues<SkipMode>(), Labels.Of, s => s.SkipMode, m => new Command.SetSkipMode(m))),
            SliderRow(Amount.SkipSeconds, s => s.SkipSeconds)),
        Ui.Section("操作"),
        Ui.Card(
            Ui.Row("快进快退", binder.Combo(Enum.GetValues<SeekStep>(), Labels.Of, s => s.SeekChoice, v => new Command.SetSeekStep(v), 110)),
            Ui.Row("长按倍速", binder.Combo(Enum.GetValues<HoldRate>(), Labels.Of, s => s.HoldChoice, v => new Command.SetHoldRate(v), 110)),
            ToggleRow(Toggle.KeepPitch, s => s.KeepPitch)),
        Ui.Section("控制栏"),
        Ui.Card(
            Ui.Row("停留", binder.Combo(Enum.GetValues<BarStay>(), Labels.Of, s => s.StayChoice, v => new Command.SetBarStay(v), 110)),
            ToggleRow(Toggle.Chapters, s => s.ChapterMarks),
            ToggleRow(Toggle.Heat, s => s.HeatCurve),
            ToggleRow(Toggle.Preview, s => s.HoverPreview)),
        Ui.Section("解码"),
        Ui.Card(
            ToggleRow(Toggle.Hwdec, s => s.Hwdec),
            SliderRow(Amount.Cache, s => s.CacheMb)));

    // ——画面——

    private FrameworkElement BuildPicture() => Stack(
        Heading("画面", Section.Picture),
        Ui.Section("增强"),
        Ui.Card(
            Ui.Row("Anime4K 超分", binder.Segmented(Enum.GetValues<Upscale>(), Labels.Of, s => s.Upscale, u => new Command.SetUpscale(u)))),
        Ui.Section("显示"),
        Ui.Card(
            Ui.Row("画面比例", binder.Combo(Enum.GetValues<Aspect>(), Labels.Of, s => s.Aspect, a => new Command.SetAspect(a), 160)),
            Ui.Row("填充方式", binder.Segmented(Enum.GetValues<Fill>(), Labels.Of, s => s.Fill, f => new Command.SetFill(f)))));

    // ——弹幕——

    private FrameworkElement BuildDanmaku() => Stack(
        Heading("弹幕", Section.Danmaku),
        Ui.Section("样式"),
        Ui.Card(
            SliderRow(Amount.Opacity, s => s.DOpacity),
            SliderRow(Amount.Size, s => s.DSize),
            SliderRow(Amount.Outline, s => s.DOutline),
            Ui.Row("字体", binder.Combo(Enum.GetValues<DanmakuFont>(), Labels.Of, s => s.DFont, f => new Command.SetDanmakuFont(f), 160))),
        Ui.Section("排布"),
        Ui.Card(
            SliderRow(Amount.Area, s => s.DArea),
            SliderRow(Amount.ScrollTime, s => s.DSeconds),
            SliderRow(Amount.Gap, s => s.DGap),
            ToggleRow(Toggle.Overlap, s => s.DOverlap)),
        Ui.Section("内容"),
        Ui.Card(
            Ui.Row("显示", DanmakuKinds(binder)),
            ToggleRow(Toggle.Merge, s => s.DMerge)),
        Ui.Section("屏蔽词"),
        Ui.Card(new Thickness(12, 10, 12, 10), BlockedWords(binder, 200)));

    /// <summary>滚动、顶部、底部、彩色四个小胶囊，开着的是深色块。播放页面板里也用。</summary>
    internal static StackPanel DanmakuKinds(Binder binder) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 8,
        HorizontalAlignment = HorizontalAlignment.Right,
        Children =
        {
            binder.Chip(Toggle.Scroll, s => s.DScroll),
            binder.Chip(Toggle.Top, s => s.DTop),
            binder.Chip(Toggle.Bottom, s => s.DBottom),
            binder.Chip(Toggle.Colored, s => s.DColored),
        },
    };

    /// <summary>屏蔽词：每个词一个小胶囊，点了删掉；后面输入新的，回车加上。播放页面板里也用。</summary>
    internal static FrameworkElement BlockedWords(Binder binder, double inputWidth)
    {
        var words = new WrapPanel { Spacing = 8, LineSpacing = 8 };
        var input = new TextBox { Width = inputWidth, PlaceholderText = "添加屏蔽词，/…/ 是正则" };
        input.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && input.Text.Trim() != "")
            {
                binder.Send(new Command.AddBlocked(input.Text.Trim()));
                input.Text = "";
                e.Handled = true;
            }
        };
        var shown = "";
        binder.OnUpdate(state =>
        {
            var key = string.Join("\n", state.Blocked.Select(word => word.Text));
            if (key == shown && words.Children.Count > 0)
            {
                return;
            }
            shown = key;
            words.Children.Clear();
            foreach (var word in state.Blocked)
            {
                var id = word.Id;
                var chip = new ToggleButton
                {
                    Style = Ui.Style("Chip"),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children = { new TextBlock { Text = word.Text }, Ui.Glyph("", 9) },
                    },
                };
                ToolTipService.SetToolTip(chip, "删掉这个屏蔽词");
                chip.Click += (_, _) => binder.Send(new Command.RemoveBlocked(id));
                words.Children.Add(chip);
            }
            words.Children.Add(input);
        });
        return words;
    }

    // ——快捷键——

    private FrameworkElement BuildKeys()
    {
        StackPanel Column(params UIElement[] children)
        {
            var stack = new StackPanel { Width = 355, Spacing = 6 };
            foreach (var child in children)
            {
                stack.Children.Add(child);
            }
            return stack;
        }
        var columns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 24,
            Children =
            {
                Column(
                    Ui.Section("播放"),
                    Ui.Card(
                        KeyRow(KeyAction.Play, k => k.Play),
                        KeyRow(KeyAction.Rewind, k => k.Rewind),
                        KeyRow(KeyAction.Forward, k => k.Forward),
                        KeyRow(KeyAction.Previous, k => k.Previous),
                        KeyRow(KeyAction.Next, k => k.Next),
                        KeyRow(KeyAction.Skip, k => k.Skip)),
                    Ui.Section("倍速"),
                    Ui.Card(
                        KeyRow(KeyAction.Faster, k => k.Faster),
                        KeyRow(KeyAction.Slower, k => k.Slower),
                        KeyRow(KeyAction.NormalSpeed, k => k.NormalSpeed),
                        HoldRow())),
                Column(
                    Ui.Section("声音"),
                    Ui.Card(
                        KeyRow(KeyAction.Louder, k => k.Louder),
                        KeyRow(KeyAction.Quieter, k => k.Quieter),
                        KeyRow(KeyAction.Mute, k => k.Mute)),
                    Ui.Section("弹幕和轨道"),
                    Ui.Card(
                        KeyRow(KeyAction.Danmaku, k => k.Danmaku),
                        KeyRow(KeyAction.DanmakuPanel, k => k.DanmakuPanel),
                        KeyRow(KeyAction.Subtitle, k => k.Subtitle),
                        KeyRow(KeyAction.Audio, k => k.Audio))),
                Column(
                    Ui.Section("画面和窗口"),
                    Ui.Card(
                        KeyRow(KeyAction.Fullscreen, k => k.Fullscreen),
                        KeyRow(KeyAction.ExitFullscreen, k => k.ExitFullscreen),
                        KeyRow(KeyAction.Episodes, k => k.Episodes),
                        KeyRow(KeyAction.Info, k => k.Info))),
            },
        };
        return Stack(Heading("快捷键", Section.Keys), columns);
    }

    /// <summary>一行快捷键：左边操作，右边键帽；点键帽再按下新的键就换掉，Esc 取消。</summary>
    private Grid KeyRow(KeyAction action, Func<Keys, string> get)
    {
        var button = new Button
        {
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        ToolTipService.SetToolTip(button, "点一下，再按下新的按键");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "快捷键 " + Labels.Of(action));
        var row = Ui.Row(Labels.Of(action), button, 42, 14);
        var label = (TextBlock)row.Children[0];
        binder.OnUpdate(state =>
        {
            if (recording?.Button != button)
            {
                button.Content = Ui.KeyCaps(get(state.Keys));
            }
            // 跳过那一行：名字里写跳过多少秒。
            if (action == KeyAction.Skip)
            {
                label.Text = $"跳过 {Labels.Number(state.SkipSeconds)} 秒";
            }
        });
        button.Click += (_, _) =>
        {
            if (recording?.Button == button)
            {
                StopRecording();
                return;
            }
            StopRecording();
            recording = (action, button);
            button.Content = new TextBlock { Text = "按下按键", Style = Ui.Style("AccentText"), FontSize = 13 };
        };
        return row;
    }

    /// <summary>长按快进：就是按住快进键，跟着快进键走，不能单独改。</summary>
    private Grid HoldRow()
    {
        var cap = Ui.Cap("");
        binder.OnUpdate(state => ((TextBlock)cap.Child).Text = $"按住 {state.Keys.HoldLabel}");
        cap.HorizontalAlignment = HorizontalAlignment.Right;
        cap.Margin = new Thickness(0, 0, 4, 0);
        return Ui.Row(Labels.Of(KeyAction.Hold), cap, 42, 14);
    }

    private void StopRecording()
    {
        if (recording is null)
        {
            return;
        }
        recording = null;
        // 换回现在的按键。
        if (binder.State is { } state)
        {
            binder.Update(state);
        }
    }

    /// <summary>
    /// 设置页开着时窗口先把按键交给这里：在录快捷键就录下来，否则 Esc 关掉设置页。
    /// </summary>
    internal void HandleKeyDown(KeyRoutedEventArgs e)
    {
        if (recording is { Action: var action })
        {
            bool Down(VirtualKey key) =>
                InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
            var (control, alt, shift) = (Down(VirtualKey.Control), Down(VirtualKey.Menu), Down(VirtualKey.Shift));
            e.Handled = true;
            if (e.Key == VirtualKey.Escape && !control && !alt && !shift)
            {
                StopRecording();
                return;
            }
            // 修饰键本身等着下一个键；认不出的键不算。
            if (Shortcut.Format(e.Key, control, alt, shift) is { } keys)
            {
                StopRecording();
                Send(new Command.SetKey(action, keys));
            }
            return;
        }
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            CloseRequested?.Invoke();
        }
    }

    // ——网络——

    /// <summary>
    /// 网络（定稿 design/player/s-net.png、s-net-direct.png）。“诊断”一张摘要卡：Wi-Fi 图标，标题写出口 IP 在哪
    /// （国内网络 / 海外网络），下面各服务一行“名字：可用 / 不可用”（都是灰字），右边刷新图标，点整张卡按现在的设置重测；
    /// 第一次打开这一类时自动测。“代理”一行代理端口：填了走 127.0.0.1:端口，空着直连。
    /// </summary>
    private FrameworkElement BuildNetwork()
    {
        Send(new Command.CheckNetwork());
        return Stack(
            Heading("网络"),
            Ui.Section("诊断"),
            Ui.Card(Diagnosis()),
            Ui.Section("代理"),
            Ui.Card(Ui.Row("代理端口", PortBox())));
    }

    /// <summary>诊断卡：整张是一个按钮，点了重测。</summary>
    private Button Diagnosis()
    {
        var title = new TextBlock { FontSize = 14, LineHeight = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) };
        var lines = new StackPanel();
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, lines } };
        var wifi = Ui.Glyph("", 20);
        wifi.VerticalAlignment = VerticalAlignment.Center;
        var again = Ui.Glyph("", 14);
        again.Style = Ui.Style("SecondaryGlyph");
        again.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { MinHeight = 76, Padding = new Thickness(16, 12, 16, 12), ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 1);
        Grid.SetColumn(again, 2);
        grid.Children.Add(wifi);
        grid.Children.Add(text);
        grid.Children.Add(again);
        binder.OnUpdate(state =>
        {
            var network = state.Network;
            title.Text = Labels.Of(network.Place);
            while (lines.Children.Count < network.Services.Length)
            {
                var line = Ui.Secondary("", 12);
                line.LineHeight = 18;
                lines.Children.Add(line);
            }
            for (var i = 0; i < network.Services.Length; i++)
            {
                var service = network.Services[i];
                ((TextBlock)lines.Children[i]).Text = $"{service.Name}：{Labels.Of(service.Status)}";
            }
        });
        var button = new Button { Style = Ui.Style("RowButton"), Content = grid };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "重新检测");
        button.Click += (_, _) =>
        {
            if (binder.State?.Network.Checking != true)
            {
                Send(new Command.CheckNetwork());
            }
        };
        return button;
    }

    /// <summary>代理端口：只能输数字；回车或离开输入框时生效，空着是直连，不在 1 到 65535 里的改回原来的。</summary>
    private TextBox PortBox()
    {
        var box = new TextBox { Width = 120, MaxLength = 5, PlaceholderText = "例：7897", HorizontalAlignment = HorizontalAlignment.Right };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "代理端口");
        static string Shown(State? state) => state is { ProxyPort: > 0 } ? state.ProxyPort.ToString() : "";
        box.BeforeTextChanging += (_, e) => e.Cancel = e.NewText.Any(c => !char.IsAsciiDigit(c));
        void Commit()
        {
            var text = box.Text.Trim();
            if (text == "")
            {
                Send(new Command.SetProxyPort(0));
            }
            else if (int.TryParse(text, out var port) && port is > 0 and <= 65535)
            {
                box.Text = port.ToString();
                Send(new Command.SetProxyPort(port));
            }
            else
            {
                box.Text = Shown(binder.State);
            }
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                Commit();
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) => Commit();
        binder.OnUpdate(state =>
        {
            // 正在输的不去改它。
            if (box.FocusState == FocusState.Unfocused)
            {
                box.Text = Shown(state);
            }
        });
        return box;
    }

    // ——关于——

    private FrameworkElement BuildAbout() => Stack(
        Heading("关于"),
        Ui.Section("源代码"),
        Ui.Card(LinkRow(Link.Source, "github.com/SubaRudesu7/Nkuplay")),
        Ui.Section("数据来源"),
        Ui.Card(
            LinkRow(Link.Dandanplay, ""),
            LinkRow(Link.Tmdb, ""),
            LinkRow(Link.BangumiData, "CC BY 4.0")));

    /// <summary>一行链接：整行点开浏览器。</summary>
    private Button LinkRow(Link link, string note)
    {
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        if (note != "")
        {
            right.Children.Add(Ui.Secondary(note));
        }
        right.Children.Add(Ui.Glyph("", 13));
        var button = new Button { Style = Ui.Style("RowButton"), Content = Ui.Row(Labels.Of(link), right) };
        button.Click += (_, _) => Send(new Command.OpenLink(link));
        return button;
    }
}
