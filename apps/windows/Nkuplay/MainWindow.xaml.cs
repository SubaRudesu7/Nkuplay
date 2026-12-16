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
    /// <summary>打开着的设置页。</summary>
    private TopPanel panel = TopPanel.None;
    /// <summary>账号的小窗口；没开过或关了时为空。</summary>
    private Views.AccountWindow? accountWindow;
    /// <summary>选择版本的小窗口；没开着时为空。</summary>
    private Views.VersionWindow? versionWindow;
    /// <summary>标题栏的账号胶囊上现在写的（昵称和头像地址）。</summary>
    private string accountShown = "";
    private State? state;
    /// <summary>页面胶囊按哪种主题配的色（浅色、深色），换了要重建。</summary>
    private ElementTheme navTheme = ElementTheme.Default;
    /// <summary>现在显示的背景图地址。</summary>
    private string background = "";
    /// <summary>窗口已经关了：这之后 AppWindow 是空的，排在队列里还没执行的事不能再动窗口。</summary>
    private bool closed;

    public MainWindow()
    {
        InitializeComponent();
        // 标题栏和底的颜色按深浅色在代码里定，换主题时重算。
        Root.ActualThemeChanged += (_, _) =>
        {
            UpdateTitleBar();
            PaintBackdrop();
        };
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
                // 不是从 SetFullscreen 出的全屏（比如系统换回了普通窗口）也要把标题栏延伸回来。
                if (!IsFullscreen)
                {
                    RestoreTitleBar();
                }
                Player.FullscreenChanged(IsFullscreen);
            }
            // 全屏进出、标题栏收起展开以后窗口按钮的宽度会变，重新量一次。
            DispatcherQueue.TryEnqueue(FitCaptionInset);
        };
        Root.Loaded += (_, _) =>
        {
            FitCaptionInset();
            PaintBackdrop();
        };
        Root.SizeChanged += (_, _) => FitCaptionInset();

        try
        {
            NkuplayFfiMethods.StartPlayer();
        }
        catch (FfiException.PlayerUnavailable error)
        {
            // 没有 libmpv 时照常启动，只是播不了。
            Debug.WriteLine($"Nkuplay: {error.reason}");
        }

        engine = new EngineHost(DispatcherQueue);
        engine.StateChanged += OnState;
        engine.EffectRequested += OnEffect;
        engine.CommandFailed += (command, error) => Debug.WriteLine($"Nkuplay: {command}: {error.Code} {error.Message}");
        Home.Attach(engine, this);
        LibraryPage.Attach(engine, this);
        SchedulePage.Attach(engine);
        Details.Attach(engine);
        Details.VersionsRequested += OpenVersions;
        Settings.Attach(engine);
        Settings.CloseRequested += () => ShowPanel(TopPanel.None);
        Settings.PickImage = () => PickFileAsync([".jpg", ".jpeg", ".png", ".bmp", ".webp"]);
        Player.Attach(engine, this);
        Closed += (_, _) =>
        {
            closed = true;
            accountWindow?.Close();
            versionWindow?.Close();
            Player.Release();
            engine.Dispose();
        };
    }

    internal bool IsFullscreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    internal void SetFullscreen(bool on)
    {
        if (on == IsFullscreen)
        {
            return;
        }
        if (on)
        {
            // 内容延伸进标题栏时，全屏后 WinUI 在最顶上留一行 1 像素的白线（microsoft-ui-xaml#12138），进全屏前先关掉延伸。
            ExtendsContentIntoTitleBar = false;
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            if (!IsFullscreen)
            {
                RestoreTitleBar();
            }
        }
        else
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            RestoreTitleBar();
        }
    }

    /// <summary>
    /// 出了全屏把内容重新延伸进标题栏。再打开延伸时 WinUI 不会重做第一次做的事：
    /// 窗口按钮的透明底、拖动区域、标题栏高度都要自己补回来。
    /// </summary>
    private void RestoreTitleBar()
    {
        if (ExtendsContentIntoTitleBar)
        {
            return;
        }
        ExtendsContentIntoTitleBar = true;
        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleDrag = null;
        UpdateDrag();
        CaptionOverVideo(Player.Visibility == Visibility.Visible);
        UpdateCaption(force: true);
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
        // 先换字体颜色，各页更新时按它配字色。
        BackdropInk.Use(state.FontColor);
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
        ShowBackground(state.Background);
        ShowAccount(state);
        accountWindow?.Update(state);
        versionWindow?.Update(state);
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
            : TitleDrag;
        if (drag != titleDrag)
        {
            titleDrag = drag;
            SetTitleBar(drag);
        }
    }

    /// <summary>打开设置页，或关掉（<see cref="TopPanel.None"/>）。</summary>
    private void ShowPanel(TopPanel which)
    {
        if (which == TopPanel.Settings && panel != TopPanel.Settings)
        {
            Settings.Reset();
        }
        panel = which;
        Settings.Visibility = panel == TopPanel.Settings ? Visibility.Visible : Visibility.Collapsed;
        UpdateDrag();
        UpdateTitleBar();
    }

    /// <summary>点标题栏的账号胶囊：打开账号的小窗口（开着就拿到前面）。</summary>
    private void OnAccount(object sender, RoutedEventArgs e)
    {
        if (state is null)
        {
            return;
        }
        if (accountWindow is null)
        {
            accountWindow = new Views.AccountWindow(engine, this, Root.ActualTheme == ElementTheme.Dark);
            accountWindow.Closed += (_, _) => accountWindow = null;
        }
        accountWindow.Open(state);
    }

    /// <summary>详情页点了有几个版本的一集：弹出选择版本的小窗口（已经开着就换成这一集）。</summary>
    private void OpenVersions(DetailVersions versions)
    {
        versionWindow?.Close();
        versionWindow = new Views.VersionWindow(engine, this, Root.ActualTheme == ElementTheme.Dark, versions);
        var opened = versionWindow;
        opened.Closed += (_, _) =>
        {
            if (versionWindow == opened)
            {
                versionWindow = null;
            }
        };
        opened.Activate();
    }

    /// <summary>登录后标题栏的胶囊是头像和昵称，没登录是“登录”。</summary>
    private void ShowAccount(State state)
    {
        var signedIn = state.AccountPhase == AccountPhase.SignedIn;
        var key = signedIn ? $"{state.AccountName}|{state.AccountAvatar.Url}" : "";
        if (key == accountShown)
        {
            return;
        }
        accountShown = key;
        AccountText.Text = signedIn ? state.AccountName : "登录";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(AccountButton, signedIn ? state.AccountName : "登录");
        var avatar = signedIn && state.AccountHasAvatar;
        AccountIcon.Visibility = avatar ? Visibility.Collapsed : Visibility.Visible;
        AccountAvatar.Visibility = avatar ? Visibility.Visible : Visibility.Collapsed;
        AccountAvatar.Fill = avatar
            ? new ImageBrush { Stretch = Stretch.UniformToFill, ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(state.AccountAvatar.Url)) }
            : null;
    }

    private void OnSettings(object sender, RoutedEventArgs e) => ShowPanel(TopPanel.Settings);

    /// <summary>标题栏的样子：页面胶囊按主题配色；在播放页上窗口按钮用白色。</summary>
    private void UpdateTitleBar()
    {
        var theme = Root.ActualTheme;
        // 标题栏压在页面底上的“Nkuplay”和齿轮：跟设置里的“字体颜色”，默认按主题。
        SettingsButton.Foreground = BackdropInk.Main(new SolidColorBrush(theme == ElementTheme.Dark
            ? Windows.UI.Color.FromArgb(0xFF, 0xC5, 0xC5, 0xC5)
            : Windows.UI.Color.FromArgb(0xFF, 0x42, 0x42, 0x45)));
        TitleText.Foreground = BackdropInk.Main(new SolidColorBrush(theme == ElementTheme.Dark
            ? Microsoft.UI.Colors.White
            : Windows.UI.Color.FromArgb(0xFF, 0x1B, 0x1B, 0x1B)));
        if (theme != navTheme)
        {
            navTheme = theme;
            // 胶囊的选中色在模板套上时就定了，换了要重建。
            navPages = [];
            if (state is not null)
            {
                UpdateNav(state);
            }
        }
        CaptionOverVideo(Player.Visibility == Visibility.Visible);
        UpdateCaption();
    }

    /// <summary>三页共用的底：没选图时是白底（深色 #202020）；选了图时图盖住它，标题栏那一行全透明。</summary>
    private void PaintBackdrop()
    {
        var dark = Root.ActualTheme == ElementTheme.Dark;
        BackPlain.Background = new SolidColorBrush(dark
            ? Windows.UI.Color.FromArgb(0xFF, 0x20, 0x20, 0x20)
            : Windows.UI.Color.FromArgb(0xFF, 0xFB, 0xFB, 0xFD));
    }

    /// <summary>换背景图；地址是空的就回到白底。</summary>
    private void ShowBackground(string url)
    {
        if (url == background)
        {
            return;
        }
        background = url;
        BackImage.Source = url == "" ? null : new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(url));
    }

    /// <summary>播放页开着时，按键都先交给它（快捷键不管焦点在哪个按钮上）。</summary>
    private void OnShadedLoaded(object sender, RoutedEventArgs e) => BackdropInk.OnShadedLoaded(sender, e);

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
    private void UpdateCaption(bool force = false)
    {
        // 全屏时内容没延伸进标题栏（见 SetFullscreen），这时设标题栏高度不起作用，出全屏时 RestoreTitleBar 再补。
        if (!ExtendsContentIntoTitleBar)
        {
            return;
        }
        var immersive = Player.Visibility == Visibility.Visible;
        var option = immersive ? TitleBarHeightOption.Collapsed : TitleBarHeightOption.Tall;
        if (force || AppWindow.TitleBar.PreferredHeightOption != option)
        {
            AppWindow.TitleBar.PreferredHeightOption = option;
            // 标题栏展开回来时窗口按钮重新占地方，右边的留白跟着变（这时窗口大小没变，不会有 SizeChanged）。
            DispatcherQueue.TryEnqueue(FitCaptionInset);
        }
    }

    /// <summary>
    /// 窗口按钮的颜色：在播放页深色的顶栏上用白色；在首页、媒体库、时间表上跟设置里的“字体颜色”；
    /// 详情页、设置页盖着标题栏时跟着主题。
    /// </summary>
    private void CaptionOverVideo(bool video)
    {
        var bar = AppWindow.TitleBar;
        var ink = state?.DetailOpen == true || panel == TopPanel.Settings ? null : BackdropInk.Caption;
        if (!video && ink is { } color)
        {
            var white = color.R > 0x80;
            bar.ButtonForegroundColor = color;
            bar.ButtonHoverForegroundColor = color;
            bar.ButtonPressedForegroundColor = color;
            bar.ButtonHoverBackgroundColor = white ? Windows.UI.Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x14, 0, 0, 0);
            bar.ButtonPressedBackgroundColor = white ? Windows.UI.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x0F, 0, 0, 0);
            bar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(0x99, color.R, color.G, color.B);
        }
        else if (video)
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
                // 玻璃胶囊里：选中的是 90% 的白底黑字（深色是 20% 的白底白字），没选中的字是 #424245（深色 82% 的白）。
                var dark = navTheme == ElementTheme.Dark;
                byte on = dark ? (byte)0x33 : (byte)0xE6;
                var text = new SolidColorBrush(dark ? Microsoft.UI.Colors.White : Windows.UI.Color.FromArgb(0xFF, 0x1D, 0x1D, 0x1F));
                pill.Resources["ToggleButtonBackgroundChecked"] = new SolidColorBrush(Windows.UI.Color.FromArgb(on, 0xFF, 0xFF, 0xFF));
                pill.Resources["ToggleButtonBackgroundCheckedPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(on * 0.85), 0xFF, 0xFF, 0xFF));
                pill.Resources["ToggleButtonBackgroundCheckedPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(on * 0.7), 0xFF, 0xFF, 0xFF));
                pill.Resources["ToggleButtonForegroundChecked"] = text;
                pill.Resources["ToggleButtonForegroundCheckedPointerOver"] = text;
                pill.Resources["ToggleButtonForegroundCheckedPressed"] = text;
                pill.Resources["ToggleButtonBorderBrushChecked"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                pill.Foreground = new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(0xD1, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0xFF, 0x42, 0x42, 0x45));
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

    /// <summary>选中现在这一页的胶囊，字加粗。</summary>
    private void MarkPills()
    {
        foreach (var pill in Nav.Children.OfType<ToggleButton>())
        {
            pill.IsChecked = (Page)pill.Tag == shown;
            pill.FontWeight = pill.IsChecked == true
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
        // 关窗口时 AppWindow.Changed 还会把它排进队列，轮到它时窗口已经关了、AppWindow 是空的。
        // 队列里的事抛异常没人接，整个应用会被系统强行结束：每次关窗口都崩溃，
        // 系统收集崩溃信息时进程还要在后台留七八秒，exe 被占着编译不了。
        if (closed)
        {
            return;
        }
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
