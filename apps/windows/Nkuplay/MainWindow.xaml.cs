using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Nkuplay.Host;
using uniffi.nkuplay_ffi;
using uniffi.nkuplay_protocol;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Page = uniffi.nkuplay_protocol.Page;

namespace Nkuplay;

/// <summary>从标题栏右边打开、盖满窗口的那一页。</summary>
internal enum TopPanel
{
    None,
    Account,
    Settings,
}

public sealed partial class MainWindow : Window
{
    /// <summary>文件选择器和拖进来的文件认这些扩展名为视频（和 core 的 VIDEO_EXTENSIONS 一致即可）。</summary>
    private static readonly string[] VideoTypes =
        [".mkv", ".mp4", ".avi", ".mov", ".webm", ".flv", ".ts", ".m2ts", ".wmv", ".rmvb", ".m4v"];

    private readonly EngineHost engine;
    /// <summary>导航里选中的页面；启动后先是“启动时打开”的那一页。</summary>
    private Page shown = Page.Home;
    private bool started;
    private List<Page> navPages = [];
    /// <summary>现在拖动窗口用的区域。</summary>
    private UIElement? titleDrag;
    /// <summary>打开着的设置页或账号页。</summary>
    private TopPanel panel = TopPanel.None;
    private State? state;
    /// <summary>页面胶囊现在是不是压在新番时间表的亚克力上（选中色不一样，要重建）。</summary>
    private bool navGlass;
    /// <summary>页面胶囊现在套的是哪种样子（普通、时间表的玻璃、媒体库的浅灰），换了要重建。</summary>
    private string navLook = "";

    public MainWindow()
    {
        InitializeComponent();
        // 媒体库上标题栏的颜色按深浅色在代码里定，换主题时重算。
        Root.ActualThemeChanged += (_, _) => UpdateTitleBar();
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(TitleDrag);
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        // 默认 1440 × 900，放在屏幕中间；屏幕小时缩到工作区里。
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min((int)(1440 * scale), work.Width);
        var height = Math.Min((int)(900 * scale), work.Height);
        AppWindow.MoveAndResize(new RectInt32(
            work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
        AppWindow.Changed += (_, args) =>
        {
            if (args.DidPresenterChange)
            {
                Player.FullscreenChanged(IsFullscreen);
            }
            // 全屏进出、标题栏收起展开以后窗口按钮的宽度会变，重新量一次。
            DispatcherQueue.TryEnqueue(FitCaptionInset);
        };
        Root.Loaded += (_, _) => FitCaptionInset();
        Root.SizeChanged += (_, _) => FitCaptionInset();

        try
        {
            NkuplayFfiMethods.StartPlayer();
        }
        catch (FfiException.PlayerUnavailable error)
        {
            // 没有 libmpv 时照常启动，只是播不了。
            Debug.WriteLine($"Nkuplay: {error.message}");
        }

        engine = new EngineHost(DispatcherQueue);
        engine.StateChanged += OnState;
        engine.EffectRequested += OnEffect;
        engine.CommandFailed += (command, error) => Debug.WriteLine($"Nkuplay: {command}: {error.Code} {error.Message}");
        Home.Attach(engine, this);
        Home.HeroUnderTitleBarChanged += _ => UpdateTitleBar();
        LibraryPage.Attach(engine, this);
        SchedulePage.Attach(engine);
        Details.Attach(engine);
        Settings.Attach(engine);
        Settings.CloseRequested += () => ShowPanel(TopPanel.None);
        Player.Attach(engine, this);
        Closed += (_, _) =>
        {
            Player.Release();
            engine.Dispose();
        };
    }

    internal bool IsFullscreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    internal void SetFullscreen(bool on)
    {
        if (on != IsFullscreen)
        {
            AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
        }
    }

    /// <summary>选一个视频文件打开。</summary>
    internal async Task PickAndOpenAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
        foreach (var type in VideoTypes)
        {
            picker.FileTypeFilter.Add(type);
        }
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (await picker.PickSingleFileAsync() is { } file)
        {
            Open(file.Path);
        }
    }

    /// <summary>选一个文件（字幕、弹幕文件）；没选时为空。</summary>
    internal async Task<string?> PickFileAsync(string[] types)
    {
        var picker = new FileOpenPicker();
        foreach (var type in types)
        {
            picker.FileTypeFilter.Add(type);
        }
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        return (await picker.PickSingleFileAsync())?.Path;
    }

    internal void Open(string path) =>
        engine.Send(new Command.OpenFile(NkuplayFfiMethods.FileSource(path)));

    /// <summary>选一个放番剧的文件夹加进媒体库。</summary>
    internal async Task PickAndAddFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (await picker.PickSingleFolderAsync() is { } folder)
        {
            engine.Send(new Command.AddFolder(NkuplayFfiMethods.FileSource(folder.Path)));
        }
    }

    /// <summary>换到导航里的一页（首页上的“观看历史 ›”这些链接也用它）。</summary>
    internal void Navigate(Page page)
    {
        shown = page;
        ShowPage();
    }

    private void OnState(State state)
    {
        this.state = state;
        if (!started)
        {
            started = true;
            shown = state.StartPage;
        }
        UpdateNav(state);
        Home.Update(state);
        LibraryPage.Update(state);
        SchedulePage.Update(state);
        Details.Update(state);
        Settings.Update(state);
        Details.Visibility = state.DetailOpen ? Visibility.Visible : Visibility.Collapsed;
        Player.Update(state);
        Root.RequestedTheme = state.Appearance switch
        {
            Appearance.Light => ElementTheme.Light,
            Appearance.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        Player.Visibility = state.HasVideo ? Visibility.Visible : Visibility.Collapsed;
        UpdateDrag();
        UpdateTitleBar();
        ShowPage();
    }

    /// <summary>播放页、详情页、设置页、账号页盖住了标题栏：拖动窗口用它们顶上那一行的空处。</summary>
    private void UpdateDrag()
    {
        UIElement drag = state?.HasVideo == true ? Player.DragRegion
            : state?.DetailOpen == true ? Details.DragRegion
            : panel == TopPanel.Settings ? Settings.DragRegion
            : panel == TopPanel.Account ? AccountDrag
            : TitleDrag;
        if (drag != titleDrag)
        {
            titleDrag = drag;
            SetTitleBar(drag);
        }
    }

    /// <summary>打开设置页、账号页，或关掉（<see cref="TopPanel.None"/>）。</summary>
    private void ShowPanel(TopPanel which)
    {
        if (which == TopPanel.Settings && panel != TopPanel.Settings)
        {
            Settings.Reset();
        }
        panel = which;
        Settings.Visibility = panel == TopPanel.Settings ? Visibility.Visible : Visibility.Collapsed;
        AccountPage.Visibility = panel == TopPanel.Account ? Visibility.Visible : Visibility.Collapsed;
        UpdateDrag();
        UpdateTitleBar();
    }

    private void OnAccount(object sender, RoutedEventArgs e) => ShowPanel(TopPanel.Account);

    private void OnSettings(object sender, RoutedEventArgs e) => ShowPanel(TopPanel.Settings);

    private void OnClosePanel(object sender, RoutedEventArgs e) => ShowPanel(TopPanel.None);

    /// <summary>
    /// 标题栏的样子：在播放页上（窗口按钮用白色）、压在首页大图上（白字，垫一层暗色），
    /// 或者首页的内容滚到它下面（垫页面底色），其他页面什么也不垫。
    /// </summary>
    private void UpdateTitleBar()
    {
        var video = Player.Visibility == Visibility.Visible;
        var onHome = shown == Page.Home && !video && Details.Visibility != Visibility.Visible && panel == TopPanel.None;
        var hero = onHome && Home.HeroUnderTitleBar;
        var glass = shown == Page.Schedule && !video && Details.Visibility != Visibility.Visible && panel == TopPanel.None;
        var library = shown == Page.Library && !video && Details.Visibility != Visibility.Visible && panel == TopPanel.None;
        TitleBar.RequestedTheme = hero || glass ? ElementTheme.Dark : ElementTheme.Default;
        TitleHeroShade.Opacity = hero ? 1 : 0;
        TitleShade.Opacity = onHome && !hero ? 1 : 0;
        Glass(glass);
        LibraryBar(library);
        CaptionOverVideo(video || hero || glass);
        UpdateCaption();
    }

    /// <summary>
    /// 新番时间表上的标题栏：页面胶囊和“登录”各包在一颗深色亚克力胶囊里，设置按钮没有底；
    /// 选中的页面是 20% 的白底白字。
    /// </summary>
    private void Glass(bool on)
    {
        NavCapsule.Padding = new Thickness(on ? 3 : 0);
        AccountButton.Height = on ? 34 : 32;
        AccountButton.Padding = new Thickness(on ? 14 : 12, 0, on ? 14 : 12, 0);
        AccountButton.CornerRadius = new CornerRadius(on ? 17 : 16);
        SettingsButton.Opacity = on ? 0.7 : 1;
        if (on)
        {
            var glass = (Brush)Application.Current.Resources["GlassDark"];
            var rim = new SolidColorBrush(Windows.UI.Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
            var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            NavCapsule.Background = glass;
            NavCapsule.BorderBrush = rim;
            AccountButton.Background = glass;
            AccountButton.BorderBrush = rim;
            SettingsButton.Background = clear;
            SettingsButton.BorderBrush = clear;
        }
        else
        {
            NavCapsule.Background = null;
            NavCapsule.BorderBrush = null;
            // 清掉才回到按钮样式里的底色。
            AccountButton.ClearValue(Control.BackgroundProperty);
            AccountButton.ClearValue(Control.BorderBrushProperty);
            SettingsButton.ClearValue(Control.BackgroundProperty);
            SettingsButton.ClearValue(Control.BorderBrushProperty);
        }
        navGlass = on;
    }

    /// <summary>
    /// 媒体库上的标题栏（定稿 design/library/lib2-a.png）：选中的页面是 6% 的黑底（深色 10% 的白）、字加粗，
    /// “登录”是 5% 的黑底（深色 8% 的白）没有边，设置按钮没有底、图标灰色。
    /// </summary>
    private void LibraryBar(bool on)
    {
        var dark = Root.ActualTheme == ElementTheme.Dark;
        if (on)
        {
            var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            AccountButton.Background = new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x0D, 0, 0, 0));
            AccountButton.BorderBrush = clear;
            SettingsButton.Background = clear;
            SettingsButton.BorderBrush = clear;
            SettingsButton.Foreground = new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(0xFF, 0xC5, 0xC5, 0xC5) : Windows.UI.Color.FromArgb(0xFF, 0x6E, 0x6E, 0x73));
        }
        else if (!navGlass)
        {
            AccountButton.ClearValue(Control.BackgroundProperty);
            AccountButton.ClearValue(Control.BorderBrushProperty);
            SettingsButton.ClearValue(Control.BackgroundProperty);
            SettingsButton.ClearValue(Control.BorderBrushProperty);
        }
        if (!on)
        {
            SettingsButton.ClearValue(Control.ForegroundProperty);
        }
        var look = navGlass ? "glass" : on ? (dark ? "library-dark" : "library") : "";
        if (look != navLook)
        {
            navLook = look;
            // 胶囊的选中色在模板套上时就定了，换了要重建。
            navPages = [];
            if (state is not null)
            {
                UpdateNav(state);
            }
        }
        MarkPills();
    }

    /// <summary>播放页开着时，按键都先交给它（快捷键不管焦点在哪个按钮上）。</summary>
    private void OnPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (Player.Visibility == Visibility.Visible)
        {
            Player.HandleKeyDown(e);
        }
        else if (Details.Visibility == Visibility.Visible && e.Key == Windows.System.VirtualKey.Escape)
        {
            // 详情页上 Esc 先关资料对话框，再是返回；播放时 Esc 留给播放页（退出全屏）。
            if (!Details.CloseInfo())
            {
                engine.Send(new Command.CloseDetails());
            }
            e.Handled = true;
        }
        else if (panel == TopPanel.Settings)
        {
            Settings.HandleKeyDown(e);
        }
        else if (panel == TopPanel.Account && e.Key == Windows.System.VirtualKey.Escape)
        {
            ShowPanel(TopPanel.None);
            e.Handled = true;
        }
    }

    private void OnPreviewKeyUp(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (Player.Visibility == Visibility.Visible)
        {
            Player.HandleKeyUp(e);
        }
    }

    /// <summary>
    /// 窗口按钮藏不藏：播放页上把标题栏收起来，右上角的三个按钮一直不出来（和原版一样，顶栏右上角什么都没有）。
    /// </summary>
    private void UpdateCaption()
    {
        var immersive = Player.Visibility == Visibility.Visible;
        var option = immersive ? TitleBarHeightOption.Collapsed : TitleBarHeightOption.Tall;
        if (AppWindow.TitleBar.PreferredHeightOption != option)
        {
            AppWindow.TitleBar.PreferredHeightOption = option;
            // 标题栏展开回来时窗口按钮重新占地方，右边的留白跟着变（这时窗口大小没变，不会有 SizeChanged）。
            DispatcherQueue.TryEnqueue(FitCaptionInset);
        }
    }

    /// <summary>窗口按钮的颜色：在播放页深色的顶栏上用白色，回到别的页面跟着主题。</summary>
    private void CaptionOverVideo(bool video)
    {
        var bar = AppWindow.TitleBar;
        if (video)
        {
            bar.ButtonForegroundColor = Microsoft.UI.Colors.White;
            bar.ButtonHoverForegroundColor = Microsoft.UI.Colors.White;
            bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF);
            bar.ButtonPressedForegroundColor = Microsoft.UI.Colors.White;
            bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF);
            bar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF);
        }
        else
        {
            bar.ButtonForegroundColor = null;
            bar.ButtonHoverForegroundColor = null;
            bar.ButtonHoverBackgroundColor = null;
            bar.ButtonPressedForegroundColor = null;
            bar.ButtonPressedBackgroundColor = null;
            bar.ButtonInactiveForegroundColor = null;
        }
    }

    /// <summary>顶栏的页面胶囊，按设置里的顺序和开关；页面没变时不重建。</summary>
    private void UpdateNav(State state)
    {
        var pages = state.NavShown.Select(item => item.Page).ToList();
        if (!pages.Contains(shown) && pages.Count > 0)
        {
            shown = pages[0];
        }
        if (!pages.SequenceEqual(navPages))
        {
            navPages = pages;
            Nav.Children.Clear();
            foreach (var page in pages)
            {
                var pill = new ToggleButton
                {
                    Content = Labels.Of(page),
                    Style = (Style)Application.Current.Resources["NavPill"],
                    Tag = page,
                };
                if (navLook.StartsWith("library"))
                {
                    var dark = navLook == "library-dark";
                    var fill = dark ? Windows.UI.Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x0F, 0, 0, 0);
                    var hover = dark ? Windows.UI.Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x16, 0, 0, 0);
                    var text = new SolidColorBrush(dark ? Microsoft.UI.Colors.White : Windows.UI.Color.FromArgb(0xFF, 0x1D, 0x1D, 0x1F));
                    pill.Resources["ToggleButtonBackgroundChecked"] = new SolidColorBrush(fill);
                    pill.Resources["ToggleButtonBackgroundCheckedPointerOver"] = new SolidColorBrush(hover);
                    pill.Resources["ToggleButtonBackgroundCheckedPressed"] = new SolidColorBrush(fill);
                    pill.Resources["ToggleButtonForegroundChecked"] = text;
                    pill.Resources["ToggleButtonForegroundCheckedPointerOver"] = text;
                    pill.Resources["ToggleButtonForegroundCheckedPressed"] = text;
                    pill.Resources["ToggleButtonBorderBrushChecked"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                    pill.Foreground = text;
                }
                else if (navGlass)
                {
                    var white = Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
                    pill.Resources["ToggleButtonBackgroundChecked"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
                    pill.Resources["ToggleButtonBackgroundCheckedPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
                    pill.Resources["ToggleButtonBackgroundCheckedPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
                    pill.Resources["ToggleButtonForegroundChecked"] = new SolidColorBrush(white);
                    pill.Resources["ToggleButtonForegroundCheckedPointerOver"] = new SolidColorBrush(white);
                    pill.Resources["ToggleButtonForegroundCheckedPressed"] = new SolidColorBrush(white);
                    pill.Resources["ToggleButtonBorderBrushChecked"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                    pill.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
                }
                pill.Click += (_, _) =>
                {
                    shown = page;
                    ShowPage();
                };
                Nav.Children.Add(pill);
            }
        }
        MarkPills();
    }

    /// <summary>选中现在这一页的胶囊；媒体库上选中的那颗字加粗。</summary>
    private void MarkPills()
    {
        foreach (var pill in Nav.Children.OfType<ToggleButton>())
        {
            pill.IsChecked = (Page)pill.Tag == shown;
            pill.FontWeight = navLook.StartsWith("library") && pill.IsChecked == true
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;
        }
    }

    private void ShowPage()
    {
        MarkPills();
        Home.Visibility = shown == Page.Home ? Visibility.Visible : Visibility.Collapsed;
        LibraryPage.Visibility = shown == Page.Library ? Visibility.Visible : Visibility.Collapsed;
        SchedulePage.Visibility = shown == Page.Schedule ? Visibility.Visible : Visibility.Collapsed;
        NotYet.Visibility = shown is Page.Home or Page.Library or Page.Schedule ? Visibility.Collapsed : Visibility.Visible;
        if (shown == Page.Schedule)
        {
            // 时间表和首页用同一份新番列表和播出时间；都只准备一次。
            engine.Send(new Command.LoadShin());
            engine.Send(new Command.LoadHome());
        }
        UpdateTitleBar();
    }

    private void OnEffect(Effect effect)
    {
        switch (effect)
        {
            case Effect.OpenUrl open:
                _ = Windows.System.Launcher.LaunchUriAsync(new Uri(open.Url));
                break;
            case Effect.RevealFolder reveal:
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{reveal.Path}\"") { UseShellExecute = true });
                break;
            case Effect.Fullscreen fullscreen:
                SetFullscreen(fullscreen.On);
                break;
        }
    }

    /// <summary>标题栏右边给系统的窗口按钮留出位置。</summary>
    private void FitCaptionInset()
    {
        var scale = Root.XamlRoot?.RasterizationScale ?? 1.0;
        // 标题栏收起着又全屏时系统给的是负数，列宽不能是负的（会抛异常闪退）。
        var inset = AppWindow.TitleBar.RightInset / scale;
        CaptionInset.Width = new GridLength(double.IsFinite(inset) && inset > 0 ? inset : 0);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Link;
            e.DragUIOverride.Caption = "播放";
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }
        var items = await e.DataView.GetStorageItemsAsync();
        var video = items.OfType<StorageFile>()
            .FirstOrDefault(file => VideoTypes.Contains(Path.GetExtension(file.Path).ToLowerInvariant()));
        if (video is not null)
        {
            Open(video.Path);
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
}
