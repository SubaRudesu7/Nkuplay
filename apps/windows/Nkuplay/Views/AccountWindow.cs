using System.Runtime.InteropServices;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;

namespace Nkuplay.Views;

/// <summary>
/// 账号的小窗口（定稿 design/account/login-*.png）：点标题栏的“登录”胶囊弹出，单独一个窗口，居中在主窗口上，
/// 高度贴着内容，底是调淡的亚克力。登录前是“Bangumi 登录”和“令牌登录”（login-1），浏览器授权时转圈（login-2），
/// 令牌登录（login-4），登录后是观看记录（login-3）。内容跟着引擎的状态换。
/// </summary>
internal sealed partial class AccountWindow : Window
{
    /// <summary>登录前和登录后的宽度。</summary>
    private const double NarrowWidth = 300, WideWidth = 340;
    /// <summary>观看记录最多露出几行，多的在窗口里滚动。</summary>
    private const int RowsShown = 5;

    private static readonly SolidColorBrush Accent = Brush(0xFF, 0x00, 0x5F, 0xB8);
    private static readonly SolidColorBrush Clear = Brush(0, 0, 0, 0);

    private readonly EngineHost engine;
    private readonly Window owner;
    private readonly bool dark;
    private readonly Grid root = new();
    private readonly TextBlock heading = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    private readonly Border dragArea = new() { Background = Clear };
    private readonly Border body = new();
    /// <summary>令牌登录那一页开着。</summary>
    private bool tokenMode;
    private TextBox? tokenBox;
    /// <summary>上次画的是什么；没变时不重画（重画会丢掉输入框里的字）。</summary>
    private string shown = "";
    private State? state;
    /// <summary>现在的宽度（登录前窄、登录后宽），和内容要的高度。</summary>
    private double width = NarrowWidth;
    private double content;
    /// <summary>改了外框、还在等页面跟着变大小：这时页面的大小还是旧的，不能拿来算。</summary>
    private bool resizing;

    internal AccountWindow(EngineHost engine, Window owner, bool dark)
    {
        this.engine = engine;
        this.owner = owner;
        this.dark = dark;
        Title = "Nkuplay";
        SystemBackdrop = new ThinAcrylic(dark);
        ExtendsContentIntoTitleBar = true;

        root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // 顶上一行：标题、空处拖动、右边 ×。
        var bar = new Grid();
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(heading);
        Grid.SetColumn(dragArea, 1);
        bar.Children.Add(dragArea);
        var close = new Button
        {
            Width = 46,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            Background = Clear,
            BorderThickness = new Thickness(0),
            Content = new FontIcon { Glyph = "", FontSize = 10 },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(close, "关闭");
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 2);
        bar.Children.Add(close);
        root.Children.Add(bar);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        root.KeyDown += OnKey;
        // 按钮的模板套上以前量出来的高度不准：内容排好以后按实际的高度再调一次。
        body.SizeChanged += (_, e) =>
        {
            content = e.NewSize.Height;
            Resize();
        };
        root.SizeChanged += (_, _) =>
        {
            resizing = false;
            Resize();
        };
        Content = root;
        SetTitleBar(dragArea);

        // 没有系统的标题栏和窗口按钮，不能拉大小，不在任务栏和 Alt+Tab 里；跟着主窗口（主窗口在前它就在前）。
        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        SetWindowLongPtr(WinRT.Interop.WindowNative.GetWindowHandle(this), -8, WinRT.Interop.WindowNative.GetWindowHandle(owner));
    }

    /// <summary>打开（已经开着就拿到前面）。</summary>
    internal void Open(State state)
    {
        tokenMode = false;
        shown = "";
        Update(state);
        Activate();
    }

    internal void Update(State state)
    {
        this.state = state;
        var signedIn = state.AccountPhase == AccountPhase.SignedIn;
        if (signedIn)
        {
            tokenMode = false;
        }
        var key = string.Join("|",
            state.AccountPhase, tokenMode, state.AccountProblem, state.AccountOauth,
            signedIn ? string.Join(",", state.AccountName, state.AccountAvatar.Url, state.AccountSynced, state.AccountSyncing) : "",
            signedIn ? string.Join(",", state.AccountWatching.Select(show => $"{show.Id}:{show.Watched}/{show.Total}:{show.When}")) : "");
        if (key == shown)
        {
            return;
        }
        shown = key;
        FrameworkElement page;
        if (signedIn)
        {
            heading.Text = "观看记录";
            page = WatchingPage(state);
        }
        else if (state.AccountPhase is AccountPhase.Authorizing or AccountPhase.Checking)
        {
            heading.Text = "登录";
            page = WaitingPage(state.AccountPhase == AccountPhase.Authorizing ? "在浏览器中授权" : "正在登录");
        }
        else if (tokenMode)
        {
            heading.Text = "令牌登录";
            page = TokenPage(state);
        }
        else
        {
            heading.Text = "登录";
            page = LoginPage(state);
        }
        body.Child = page;
        Fit(signedIn ? WideWidth : NarrowWidth);
    }

    // ——几页——

    /// <summary>登录前：头像图标、“Bangumi 登录”、“令牌登录”。</summary>
    private FrameworkElement LoginPage(State state)
    {
        var page = Column(new Thickness(28, 20, 28, 28));
        page.Children.Add(new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(28),
            Background = Brush(0x1A, 0x00, 0x5F, 0xB8),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new FontIcon { Glyph = "", FontSize = 24, Foreground = Accent },
        });
        var oauth = AccentButton("Bangumi 登录", () => engine.Send(new Command.SignIn()));
        oauth.Margin = new Thickness(0, 22, 0, 0);
        oauth.IsEnabled = state.AccountOauth;
        if (!state.AccountOauth)
        {
            ToolTipService.SetToolTip(oauth, "这个版本不能用 OAuth 登录");
        }
        page.Children.Add(oauth);
        var token = Link("令牌登录", () =>
        {
            tokenMode = true;
            Refresh();
        });
        token.Margin = new Thickness(0, 14, 0, 0);
        token.HorizontalAlignment = HorizontalAlignment.Center;
        page.Children.Add(token);
        AddProblem(page, state);
        return page;
    }

    /// <summary>等浏览器授权、或者正在用令牌登录：转圈和“取消”。</summary>
    private FrameworkElement WaitingPage(string text)
    {
        var page = Column(new Thickness(28, 20, 28, 28));
        page.Children.Add(new ProgressRing { Width = 44, Height = 44, IsActive = true, HorizontalAlignment = HorizontalAlignment.Center });
        page.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            FontFamily = new FontFamily("Segoe UI Variable Display, Microsoft YaHei UI"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 20),
        });
        page.Children.Add(PlainButton("取消", () => engine.Send(new Command.CancelSignIn())));
        return page;
    }

    /// <summary>令牌登录：输入框、去 next.bgm.tv 拿令牌的链接、“返回”“登录”。</summary>
    private FrameworkElement TokenPage(State state)
    {
        var page = Column(new Thickness(20, 14, 20, 20));
        var keep = tokenBox?.Text ?? "";
        tokenBox = new TextBox { PlaceholderText = "粘贴令牌", Height = 34, FontSize = 13, Text = keep };
        // 回车就登录（输入框自己会把回车标成处理过，所以要连处理过的一起收）。
        tokenBox.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                SendToken();
                e.Handled = true;
            }
        }), true);
        page.Children.Add(tokenBox);
        var get = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        get.Children.Add(new TextBlock { Text = "在 next.bgm.tv 获取", FontSize = 13 });
        get.Children.Add(new FontIcon { Glyph = "", FontSize = 11 });
        var link = Link(get, () => engine.Send(new Command.OpenTokenPage()));
        link.HorizontalAlignment = HorizontalAlignment.Right;
        link.Margin = new Thickness(0, 8, 0, 18);
        page.Children.Add(link);
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(PlainButton("返回", () =>
        {
            tokenMode = false;
            Refresh();
        }));
        var go = AccentButton("登录", SendToken);
        Grid.SetColumn(go, 1);
        row.Children.Add(go);
        page.Children.Add(row);
        AddProblem(page, state);
        DispatcherQueue.TryEnqueue(() => tokenBox?.Focus(FocusState.Programmatic));
        return page;
    }

    private void SendToken()
    {
        var token = tokenBox?.Text.Trim() ?? "";
        if (token != "")
        {
            engine.Send(new Command.SignInWithToken(token));
        }
    }

    /// <summary>登录后：头像、昵称、上次同步，“立即同步”“退出”；下面是 Bangumi 上在看的番。</summary>
    private FrameworkElement WatchingPage(State state)
    {
        var page = new StackPanel();
        var me = new Grid { Padding = new Thickness(16, 6, 16, 12), ColumnSpacing = 10 };
        me.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        me.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        me.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        me.Children.Add(Avatar(state, 32));
        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(new TextBlock { Text = state.AccountName, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var note = state.AccountSyncing ? "正在同步"
            : state.AccountProblem != "" ? state.AccountProblem
            : state.AccountSynced != "" ? $"上次同步 {state.AccountSynced}"
            : "";
        if (note != "")
        {
            who.Children.Add(new TextBlock { Text = note, FontSize = 12, Foreground = Sub(), Margin = new Thickness(0, 1, 0, 0) });
        }
        Grid.SetColumn(who, 1);
        me.Children.Add(who);
        var acts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var sync = Link("立即同步", () => engine.Send(new Command.SyncAccount()));
        sync.IsEnabled = !state.AccountSyncing;
        acts.Children.Add(sync);
        acts.Children.Add(Link("退出", () => engine.Send(new Command.SignOut())));
        Grid.SetColumn(acts, 2);
        me.Children.Add(acts);
        page.Children.Add(me);
        if (state.AccountWatching.Length == 0)
        {
            return page;
        }
        page.Children.Add(new Border { Height = 1, Margin = new Thickness(16, 0, 16, 0), Background = dark ? Brush(0x14, 0xFF, 0xFF, 0xFF) : Brush(0x12, 0, 0, 0) });
        var rows = new StackPanel { Padding = new Thickness(8, 6, 8, 8) };
        foreach (var show in state.AccountWatching)
        {
            rows.Children.Add(Row(show));
        }
        // 一行 60 高：露出 5 行，多的滚动。
        page.Children.Add(new ScrollViewer { Content = rows, MaxHeight = RowsShown * 60 + 14, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return page;
    }

    /// <summary>观看记录的一行：海报、番名和时间、“7 / 12”和进度条。</summary>
    private Grid Row(WatchingShow show)
    {
        var row = new Grid { Padding = new Thickness(8, 6, 8, 6), ColumnSpacing = 12, CornerRadius = new CornerRadius(6), Background = Clear };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var poster = new Border { Width = 34, Height = 48, CornerRadius = new CornerRadius(4), Background = dark ? Brush(0x1F, 0xFF, 0xFF, 0xFF) : Brush(0x14, 0, 0, 0) };
        if (show.HasPoster)
        {
            poster.Background = new ImageBrush { Stretch = Stretch.UniformToFill, ImageSource = new BitmapImage(new Uri(show.Poster.Url)) };
        }
        row.Children.Add(Shadows.Under(poster, 4, 1, 0.1f));
        var text = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        var head = new Grid { ColumnSpacing = 10 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = show.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var when = new TextBlock { Text = show.When, FontSize = 12, Foreground = Sub() };
        Grid.SetColumn(when, 1);
        head.Children.Add(when);
        text.Children.Add(head);
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.Children.Add(new TextBlock { Text = show.Total > 0 ? $"{show.Watched} / {show.Total}" : $"{show.Watched}", FontSize = 12, Foreground = Sub() });
        var track = new Grid { Height = 3, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Background = dark ? Brush(0x24, 0xFF, 0xFF, 0xFF) : Brush(0x14, 0, 0, 0) };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(show.Bar, 0.0001), GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - show.Bar, 0.0001), GridUnitType.Star) });
        track.Children.Add(new Border { Background = dark ? Brush(0xFF, 0x60, 0xCD, 0xFF) : Accent });
        Grid.SetColumn(track, 1);
        line.Children.Add(track);
        text.Children.Add(line);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        // 指针停上去淡淡一层。
        row.PointerEntered += (_, _) => row.Background = dark ? Brush(0x0F, 0xFF, 0xFF, 0xFF) : Brush(0x0A, 0, 0, 0);
        row.PointerExited += (_, _) => row.Background = Clear;
        return row;
    }

    // ——零件——

    private static StackPanel Column(Thickness padding) => new() { Padding = padding, HorizontalAlignment = HorizontalAlignment.Stretch };

    private static Button AccentButton(string text, Action click)
    {
        var button = new Button
        {
            Content = text,
            Height = 36,
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = Ui.Style("AccentButtonStyle"),
        };
        button.Click += (_, _) => click();
        return button;
    }

    private static Button PlainButton(string text, Action click)
    {
        var button = new Button { Content = text, Height = 36, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Stretch };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>蓝字的文字按钮（“令牌登录”“立即同步”“退出”）。</summary>
    private Button Link(object content, Action click)
    {
        var button = new Button
        {
            Content = content is string text ? new TextBlock { Text = text, FontSize = 13 } : content,
            Padding = new Thickness(8, 4, 8, 4),
            Background = Clear,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(5),
            Foreground = dark ? Brush(0xFF, 0x60, 0xCD, 0xFF) : Accent,
        };
        button.Resources["ButtonForegroundPointerOver"] = button.Foreground;
        button.Resources["ButtonForegroundPressed"] = button.Foreground;
        // 不能点时只是字变灰，不出底色块。
        button.Resources["ButtonBackgroundDisabled"] = Clear;
        button.Resources["ButtonBorderBrushDisabled"] = Clear;
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>头像：Bangumi 的头像图；没有时是蓝色圆底的人形图标。</summary>
    private static FrameworkElement Avatar(State state, double size)
    {
        if (state.AccountHasAvatar)
        {
            return new Ellipse
            {
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new ImageBrush { Stretch = Stretch.UniformToFill, ImageSource = new BitmapImage(new Uri(state.AccountAvatar.Url)) },
            };
        }
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(0xFF, 0x8A, 0xB4, 0xE8), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(0xFF, 0x4A, 0x7F, 0xC8), Offset = 1 },
                },
            },
            Child = new FontIcon { Glyph = "", FontSize = size * 0.47, Foreground = Brush(0xFF, 0xFF, 0xFF, 0xFF) },
        };
    }

    /// <summary>出了问题时在下面写一句（“令牌无效”）。</summary>
    private void AddProblem(StackPanel page, State state)
    {
        if (state.AccountProblem != "")
        {
            page.Children.Add(new TextBlock
            {
                Text = state.AccountProblem,
                FontSize = 12,
                Margin = new Thickness(0, 10, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = dark ? Brush(0xFF, 0xFF, 0x99, 0xA4) : Brush(0xFF, 0xC4, 0x2B, 0x1C),
            });
        }
    }

    private SolidColorBrush Sub() => dark ? Brush(0xFF, 0x98, 0x98, 0x9D) : Brush(0xFF, 0x6E, 0x6E, 0x73);

    /// <summary>按现在的状态重画（切换令牌登录这种只在界面上的）。</summary>
    private void Refresh()
    {
        shown = "";
        if (state is not null)
        {
            Update(state);
        }
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    /// <summary>宽度定死，高度贴着内容；居中在主窗口上。</summary>
    private void Fit(double width)
    {
        this.width = width;
        body.Measure(new Size(width, double.PositiveInfinity));
        content = body.DesiredSize.Height;
        Resize();
    }

    /// <summary>
    /// 按内容的高度定窗口大小，居中在主窗口上。
    /// 没有标题栏的窗口按“客户区”定大小会多出一截（系统还算着标题栏），所以排好以后按页面实际的大小再改外框。
    /// </summary>
    private void Resize()
    {
        if (resizing)
        {
            return;
        }
        var scale = owner.Content?.XamlRoot?.RasterizationScale ?? 1.0;
        var height = 32 + content;
        if (root.ActualHeight <= 0)
        {
            AppWindow.ResizeClient(new SizeInt32((int)Math.Round(width * scale), (int)Math.Round(height * scale)));
        }
        else
        {
            var dw = (int)Math.Round((width - root.ActualWidth) * scale);
            var dh = (int)Math.Round((height - root.ActualHeight) * scale);
            if (dw != 0 || dh != 0)
            {
                resizing = true;
                var outer = AppWindow.Size;
                AppWindow.Resize(new SizeInt32(outer.Width + dw, outer.Height + dh));
            }
        }
        var size = AppWindow.Size;
        var main = owner.AppWindow;
        AppWindow.Move(new PointInt32(
            main.Position.X + (main.Size.Width - size.Width) / 2,
            main.Position.Y + (main.Size.Height - size.Height) / 2));
    }

    private static SolidColorBrush Brush(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
}
