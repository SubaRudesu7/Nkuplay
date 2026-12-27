using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nkuplay.Host;
using uniffi.nkuplay_ffi;
using uniffi.nkuplay_protocol;
using Windows.System;
using Windows.UI.Core;

namespace Nkuplay.Views;

/// <summary>
/// 播放页：画面盖满窗口，上下栏压在画面上，一会儿不动就收起。播放、跳转、音量这些都发命令给引擎，
/// 引擎再交给播放器；画面由播放内核直接画进 <see cref="SwapChainPanel"/>。
/// </summary>
public sealed partial class PlayerView : UserControl
{
    /// <summary>倍速菜单里的几档。</summary>
    private static readonly double[] Speeds = [3.0, 2.0, 1.5, 1.25, 1.0, 0.75, 0.5];
    /// <summary>按住快进键多久算长按。</summary>
    private static readonly TimeSpan HoldAfter = TimeSpan.FromMilliseconds(400);

    private EngineHost? engine;
    private MainWindow? window;
    private State? state;

    /// <summary>挂给播放内核的面板接口；挂着时不为零。</summary>
    private IntPtr panel;
    private bool rendering;
    private DateTime lastClock;
    /// <summary>播放键现在显示的是“暂停”（在播）还是“播放”。</summary>
    private bool? shownPlaying;

    /// <summary>最后一次有操作的时刻；过了“控制栏停留”的秒数就收起上下栏。</summary>
    private DateTime lastInput = DateTime.UtcNow;
    private bool barsShown = true;
    /// <summary>上下栏收起时指针也藏起来；这里记着藏没藏，好成对地显示回来。</summary>
    private bool cursorHidden;
    /// <summary>
    /// 上次算动了时鼠标指针在屏幕上的位置（像素）；收起上下栏时也记成那一刻的。不用播放页里的坐标：指针没动，
    /// 系统也会在藏指针、换页、进出全屏后补发“移动”，播放页挪了位置时按它里面的坐标比，就会当成动了。
    /// </summary>
    private ScreenPoint lastPointer;
    /// <summary>
    /// 鼠标离开 <see cref="lastPointer"/> 这么多像素才算动了：放着不动它也会自己抖一两个像素，
    /// 沉浸时不能因为这个把指针和上下栏叫回来。
    /// </summary>
    private const int MoveDistance = 5;
    private bool overBar;
    private int openFlyouts;
    private bool seeking;

    /// <summary>单击要等一个双击的时间，确认不是双击才暂停 / 继续。</summary>
    private readonly DispatcherTimer tap = new();
    /// <summary>快进键按下的时刻，和是不是已经算长按了。</summary>
    private DateTime? holdSince;
    private bool holding;
    /// <summary>按状态更新控件时，控件的变化不当成用户的操作。</summary>
    private bool updating;

    /// <summary>沉浸时调音量，画面中间的音量提示停留多久（之后 0.2 秒淡出）。</summary>
    private static readonly TimeSpan VolumeHintStay = TimeSpan.FromSeconds(1);
    private readonly DispatcherTimer volumeHint = new();

    public PlayerView()
    {
        InitializeComponent();
        // 离开播放页时指针一定要显示回来。
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            if (Visibility != Visibility.Visible)
            {
                HideCursor(false);
            }
        });
        tap.Interval = TimeSpan.FromMilliseconds(GetDoubleClickTime());
        tap.Tick += (_, _) =>
        {
            tap.Stop();
            Send(new Command.TogglePlay());
        };

        Previous.Content = Icon("prev", 22);
        Next.Content = Icon("next", 22);
        // “弹”字图标：SVG 里的文字画不出来，用一个圆角框加一个字拼出来，和 danmaku.svg 一样。
        DanmakuIcon.Content = new Grid
        {
            Width = 22,
            Height = 22,
            Children =
            {
                new Border
                {
                    Width = 20.8,
                    Height = 17.1,
                    CornerRadius = new CornerRadius(3),
                    BorderThickness = new Thickness(1.6),
                    BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.White),
                },
                new TextBlock
                {
                    Text = "弹",
                    FontSize = 11,
                    FontFamily = new FontFamily("Microsoft YaHei"),
                    Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            },
        };
        Volume.Content = Icon("volume", 22);
        PanelButton.Content = Icon("settings", 22);
        Fullscreen.Content = Icon("fullscreen", 22);
        PlayPause.Content = Icon("pause", 26);
        foreach (var speed in Speeds)
        {
            var item = new RadioMenuFlyoutItem { Text = $"{speed}×", GroupName = "speed", Tag = speed };
            item.Click += (_, _) => Send(new Command.SetSpeed(speed));
            SpeedMenu.Items.Add(item);
        }

        // 进度条：拖动时不跟着播放走，松开时跳过去。点在条上也是按下、松开。
        Seek.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => seeking = true), true);
        Seek.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndSeek()), true);
        Seek.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndSeek()), true);

        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => OnShownChanged());
        PanelView.CloseRequested += ClosePanel;
        Root.SizeChanged += (_, _) => PlacePanel();
        BottomBar.SizeChanged += (_, _) => PlacePanel();

        // 音量胶囊的投影：大约 0 12 32 #0006，照着圆角底色的形状。
        Shadows.Drop(VolumeShadow, VolumeBack, 32, 12, 0.4f);
        volumeHint.Interval = VolumeHintStay;
        volumeHint.Tick += (_, _) => HideVolumeHint();
    }

    /// <summary>拖动窗口用的区域：顶栏空着的地方。</summary>
    internal FrameworkElement DragRegion => DragArea;

    internal void Attach(EngineHost engine, MainWindow window)
    {
        this.engine = engine;
        this.window = window;
        engine.PlaybackChanged += _ => UpdateClock(force: true);
        PanelView.Attach(engine, window);
        Match.Attach(engine);
    }

    /// <summary>窗口关闭时：放开画面。</summary>
    internal void Release() => DetachVideo();

    internal void FullscreenChanged(bool fullscreen)
    {
        Fullscreen.Content = Icon(fullscreen ? "exit_fullscreen" : "fullscreen", 22);
        ToolTipService.SetToolTip(Fullscreen, fullscreen ? "退出全屏" : "全屏");
        ToolTipService.SetToolTip(Back, fullscreen ? "退出全屏" : "返回");
        // 进出全屏时系统会把指针换回箭头（用快捷键时上下栏是收着的）：上下栏一起出来，过一会儿再一起收。
        if (Visibility == Visibility.Visible)
        {
            Active();
        }
    }

    internal void Update(State state)
    {
        this.state = state;
        if (!state.HasVideo)
        {
            return;
        }
        PanelView.Update(state);
        Match.Update(state);
        updating = true;
        PlayTitle.Text = state.PlayTitle;
        PlaySubtitle.Text = state.PlaySubtitle;
        PlaySubtitle.Visibility = state.PlaySubtitle == "" ? Visibility.Collapsed : Visibility.Visible;
        Previous.IsEnabled = state.HasPrevious;
        Next.IsEnabled = state.HasNext;
        DanmakuSwitch.IsOn = state.DanmakuVisible;
        Speed.Content = state.SpeedText;
        foreach (var item in SpeedMenu.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.IsChecked = (double)item.Tag == state.Speed;
        }
        VolumeSlider.Value = state.Volume;
        VolumeText.Text = $"{state.VolumePercent}%";
        ShowVolume(state.VolumePercent);
        Volume.Content = Icon(state.Muted ? "mute" : "volume", 22);

        SkipButton.Visibility = state.SkipShown ? Visibility.Visible : Visibility.Collapsed;
        SkipText.Text = state.SkipOutro ? "跳过片尾" : "跳过片头";
        SkipLabel.Text = state.SkipLabel;
        NextCard.Visibility = state.NextShown ? Visibility.Visible : Visibility.Collapsed;
        NextLeft.Text = $"{state.NextLeft} 秒后播放";
        NextCode.Text = state.NextCode;
        NextTitle.Text = state.NextTitle;
        NextTitle.Visibility = state.NextTitle == "" ? Visibility.Collapsed : Visibility.Visible;
        FastToast.Visibility = state.Fast ? Visibility.Visible : Visibility.Collapsed;
        FastText.Text = $"{state.HoldSpeed / 10.0:0.0}×";
        updating = false;
        UpdateClock(force: true);
    }

    // ——画面——

    private void OnShownChanged()
    {
        if (Visibility == Visibility.Visible)
        {
            if (!rendering)
            {
                rendering = true;
                CompositionTarget.Rendering += OnRendering;
            }
            lastInput = DateTime.UtcNow;
            ShowBars(true);
            AttachVideo();
            // 刚显示出来时还不能拿焦点，等这一轮排版完；这时还拿不到的，KeepFocus 接着拿。
            DispatcherQueue.TryEnqueue(() => Focus(FocusState.Programmatic));
        }
        else
        {
            if (rendering)
            {
                rendering = false;
                CompositionTarget.Rendering -= OnRendering;
            }
            DetachVideo();
            ClosePanel();
            HideVolumeHint();
        }
    }

    private (uint Width, uint Height, double Scale) VideoSize()
    {
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        return ((uint)Math.Round(Video.ActualWidth * scale), (uint)Math.Round(Video.ActualHeight * scale), scale);
    }

    private void AttachVideo()
    {
        if (panel != IntPtr.Zero || Visibility != Visibility.Visible)
        {
            return;
        }
        var (width, height, scale) = VideoSize();
        if (width == 0 || height == 0)
        {
            // 还没排版：等 SizeChanged。
            return;
        }
        panel = VideoSurface.Acquire(Video);
        NkuplayFfiMethods.AttachSwapChainPanel((ulong)panel, width, height, scale);
    }

    private void DetachVideo()
    {
        if (panel == IntPtr.Zero)
        {
            return;
        }
        NkuplayFfiMethods.DetachVideo();
        VideoSurface.Release(panel);
        panel = IntPtr.Zero;
    }

    private void OnVideoSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (panel == IntPtr.Zero)
        {
            AttachVideo();
            return;
        }
        var (width, height, scale) = VideoSize();
        NkuplayFfiMethods.ResizeVideo(width, height, scale);
    }

    /// <summary>每次屏幕刷新：让内核画一帧；每 0.1 秒更新一次时间、看要不要收起上下栏、焦点在不在。</summary>
    private void OnRendering(object? sender, object e)
    {
        NkuplayFfiMethods.Frame();
        UpdateClock(force: false);
    }

    // ——进度和时间——

    private void UpdateClock(bool force)
    {
        var now = DateTime.UtcNow;
        if (!force && now - lastClock < TimeSpan.FromMilliseconds(100))
        {
            return;
        }
        lastClock = now;
        if (engine is null || state is null)
        {
            return;
        }
        var playback = engine.Playback;
        var duration = (playback.DurationMs ?? 0) / 1000.0;
        // 两次报告之间按倍速自己往前推。
        var position = playback.PositionMs / 1000.0;
        if (playback.Phase == PlayPhase.Playing)
        {
            var speed = state.Fast ? state.HoldSpeed / 10.0 : state.Speed;
            position += (now - engine.PlaybackAt).TotalSeconds * speed;
        }
        if (duration > 0)
        {
            position = Math.Min(position, duration);
        }
        var hours = duration >= 3600;
        TimeAt.Text = Labels.Clock(position, hours);
        TimeTotal.Text = $" / {Labels.Clock(duration, hours)}";
        if (!seeking)
        {
            Seek.Value = duration > 0 ? position / duration : 0;
        }
        var playing = playback.Phase is PlayPhase.Playing or PlayPhase.Buffering;
        if (playing != shownPlaying)
        {
            shownPlaying = playing;
            PlayPause.Content = Icon(playing ? "pause" : "play", 26);
            ToolTipService.SetToolTip(PlayPause, playing ? "暂停" : "播放");
        }

        // 指针和上下栏一起出来、一起收：指针在窗口的边框、标题栏上时藏不了，上下栏就得在；指针停在那里和停在栏上一样，不收。
        var onFrame = OverFrame();
        if (onFrame && !barsShown)
        {
            Active();
        }

        // 一会儿不动就收起上下栏；指针在栏上、弹出层开着、正在拖进度条时不收。
        var stay = TimeSpan.FromSeconds(Math.Max(1, state.BarStay));
        var busy = overBar || onFrame || openFlyouts > 0 || seeking || PanelOpen || Match.Visibility == Visibility.Visible;
        if (barsShown && !busy && now - lastInput > stay)
        {
            ShowBars(false);
        }
        KeepFocus();
    }

    /// <summary>
    /// 播放页开着时把键盘焦点留在播放页里。WinUI 只把按键交给有焦点的元素，窗口里没有焦点时快捷键就没用，
    /// 要点一下画面才好：首页的卡片拿不到焦点，详情页点过的那一集重建后焦点会丢，播放页刚显示时也常拿不到焦点。
    /// 所以每 0.1 秒看一次，焦点不在播放页里就拿回来；弹出层开着时不抢（一抢它就关了）。
    /// </summary>
    private void KeepFocus()
    {
        if (Visibility != Visibility.Visible || XamlRoot is null || openFlyouts > 0
            || VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Count > 0)
        {
            return;
        }
        if (FocusManager.GetFocusedElement(XamlRoot) is UIElement focused && IsMine(focused))
        {
            return;
        }
        Focus(FocusState.Programmatic);
    }

    /// <summary>这个元素在不在播放页里（面板、手动匹配的输入框也算）。</summary>
    private bool IsMine(DependencyObject element)
    {
        for (var at = element; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at == this)
            {
                return true;
            }
        }
        return false;
    }

    private void EndSeek()
    {
        if (!seeking)
        {
            return;
        }
        seeking = false;
        Send(new Command.Seek(Seek.Value));
    }

    /// <summary>显示或收起上下栏；收起时（沉浸）指针也藏起来，鼠标挪开一点就回来（见 <see cref="OnPointerMoved"/>）。</summary>
    private void ShowBars(bool shown)
    {
        barsShown = shown;
        foreach (var bar in new FrameworkElement[] { TopBar, BottomBar })
        {
            bar.Opacity = shown ? 1 : 0;
            bar.IsHitTestVisible = shown;
        }
        if (!shown)
        {
            // 从藏起来的这一刻起算：指针进播放页以后一直没动过时，lastPointer 还是以前的，藏指针后补发的“移动”会被当成动了。
            GetCursorPos(out lastPointer);
        }
        HideCursor(!shown);
    }

    /// <summary>
    /// 藏起或显示指针（原来上下栏收起时只是把栏变透明，指针一直在：沉浸时指针不藏的原因）。
    /// 指针归 WinUI 管，Win32 的 ShowCursor、SetCursor 不起作用（试过：计数变了，指针还在），
    /// 所以换成一个透明的光标，显示时换回默认。
    /// 只设 ProtectedCursor 不够：WinUI 要等指针动了才重新看指针在哪个元素上，进播放页以后指针一直没动的话，
    /// 它还当指针停在原来那一页上，播放页的光标不起作用，沉浸时指针就不藏。所以同时直接设给整个窗口内容的指针源，
    /// 指针动了以后再由 WinUI 按指针下面的元素管。
    /// </summary>
    private void HideCursor(bool hide)
    {
        if (hide == cursorHidden)
        {
            return;
        }
        cursorHidden = hide;
        ProtectedCursor = hide ? Blank : null;
        var cursor = hide ? Blank : Arrow;
        if (cursor is null || XamlRoot?.ContentIsland is not { } island)
        {
            return;
        }
        try
        {
            InputPointerSource.GetForIsland(island).Cursor = cursor;
        }
        catch (Exception)
        {
            // 取不到指针源时只靠 ProtectedCursor（指针动过以后照样能藏）。
        }
    }

    private static InputCursor? arrow;

    /// <summary>默认的箭头光标。</summary>
    private static InputCursor Arrow => arrow ??= InputSystemCursor.Create(InputSystemCursorShape.Arrow);

    private static InputCursor? blank;

    /// <summary>
    /// 透明光标：引擎 nkuplay_ffi.dll 里名叫 BLANK 的资源（见 resources/cursor）。
    /// exe 的资源归 Windows App SDK 生成的清单管，放不进去。取不到时为空（不藏）。
    /// </summary>
    private static InputCursor? Blank
    {
        get
        {
            if (blank is null)
            {
                try
                {
                    blank = InputDesktopNamedResourceCursor.CreateFromModule("nkuplay_ffi.dll", "BLANK");
                }
                catch (Exception)
                {
                    return null;
                }
            }
            return blank;
        }
    }

    private void Active()
    {
        lastInput = DateTime.UtcNow;
        if (!barsShown)
        {
            ShowBars(true);
        }
    }

    /// <summary>
    /// 指针动了：叫出上下栏，停留的时间重新算。鼠标（触控板）要在屏幕上离开上次算动了的地方 <see cref="MoveDistance"/> 像素才算，
    /// 自己抖、系统补发的“移动”都不算；触摸和笔碰到画面就算。
    /// </summary>
    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType is PointerDeviceType.Mouse or PointerDeviceType.Touchpad)
        {
            if (!GetCursorPos(out var at)
                || (Math.Abs(at.X - lastPointer.X) < MoveDistance && Math.Abs(at.Y - lastPointer.Y) < MoveDistance))
            {
                return;
            }
            lastPointer = at;
        }
        Active();
    }

    /// <summary>
    /// 指针在窗口的边框或标题栏上。窗口模式时顶栏空着的地方（<see cref="DragArea"/>）能拖窗口，就是标题栏：
    /// 那里的指针归系统管，播放页藏不了它，也收不到那里的“移动”。全屏时没有标题栏，不会在那上面。
    /// </summary>
    private bool OverFrame()
    {
        if (window is null || window.IsFullscreen || !GetCursorPos(out var at))
        {
            return false;
        }
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        if (GetAncestor(WindowFromPoint(at), RootWindow) != handle)
        {
            // 指针在别的窗口上。
            return false;
        }
        // 2 是标题栏，10 到 17 是四边和四角（1 是窗口里面）。
        var hit = SendMessage(handle, HitTest, IntPtr.Zero, (at.Y << 16) | (at.X & 0xFFFF)).ToInt64();
        return hit is 2 or (>= 10 and <= 17);
    }

    private void OnBarEntered(object sender, PointerRoutedEventArgs e) => overBar = true;

    private void OnBarExited(object sender, PointerRoutedEventArgs e) => overBar = false;

    /// <summary>
    /// 弹出层跟着窗口的深浅（默认跟随系统），不跟着深色的底栏。倍速菜单和右键菜单挂在底栏外面，本来就跟着窗口；
    /// 音量胶囊挂在底栏的音量按钮上：这时外框已经做好了，换外框的样式不起作用，所以把深浅直接设在内容上。
    /// </summary>
    private void OnFlyoutOpening(object? sender, object e)
    {
        openFlyouts++;
        if (sender is Flyout { Content: FrameworkElement content })
        {
            content.RequestedTheme = (window?.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;
        }
    }

    /// <summary>倍速按钮：把替身挪到按钮的位置、大小一样，再在替身上打开菜单（为什么见 XAML 里 SpeedAnchor）。</summary>
    private void OnSpeed(object sender, RoutedEventArgs e)
    {
        var at = Speed.TransformToVisual(Root).TransformPoint(default);
        SpeedAnchor.Margin = new Thickness(at.X, at.Y, 0, 0);
        SpeedAnchor.Width = Speed.ActualWidth;
        SpeedAnchor.Height = Speed.ActualHeight;
        SpeedAnchor.UpdateLayout();
        SpeedMenu.ShowAt(SpeedAnchor);
    }

    private void OnFlyoutClosed(object? sender, object e)
    {
        openFlyouts = Math.Max(0, openFlyouts - 1);
        Active();
        Focus(FocusState.Programmatic);
    }

    // ——面板——

    private bool PanelOpen => PanelView.Visibility == Visibility.Visible;

    /// <summary>
    /// 面板紧贴在设置按钮正上方（定稿 light-panel-hug.png）：底边离按钮 8，右边和底栏右端一齐（离窗口 24），
    /// 会盖住进度条最右边一段；最高到顶栏下面。窗口、底栏大小变了重新算。
    /// </summary>
    private void PlacePanel()
    {
        if (Root.ActualHeight <= 0 || PanelButton.ActualHeight <= 0)
        {
            return;
        }
        var top = PanelButton.TransformToVisual(Root).TransformPoint(default).Y;
        PanelView.Margin = new Thickness(0, 0, 24, Math.Max(0, Root.ActualHeight - top + 8));
        PanelView.MaxHeight = Math.Max(200, top - 8 - TopBar.ActualHeight);
    }

    /// <summary>打开面板的一页；已经开着这一页就关掉。</summary>
    private void TogglePanel(PanelTab tab)
    {
        if (PanelOpen && PanelView.Tab == tab)
        {
            ClosePanel();
            return;
        }
        PlacePanel();
        PanelDismiss.Visibility = Visibility.Visible;
        PanelView.Visibility = Visibility.Visible;
        PanelView.Show(tab);
        PanelButton.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        Active();
    }

    private void ClosePanel()
    {
        if (!PanelOpen)
        {
            return;
        }
        PanelView.Visibility = Visibility.Collapsed;
        PanelDismiss.Visibility = Visibility.Collapsed;
        PanelButton.ClearValue(BackgroundProperty);
        Active();
        Focus(FocusState.Programmatic);
    }

    /// <summary>面板开着时按在面板外面：只关面板，这一下不交给底下的按钮和画面（右键也一样）。</summary>
    private void OnPanelDismiss(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        ClosePanel();
    }

    /// <summary>底栏的设置按钮：开着就关，关着就打开上次那一页（第一次是弹幕页）。</summary>
    private void OnPanelButton(object sender, RoutedEventArgs e)
    {
        if (PanelOpen)
        {
            ClosePanel();
        }
        else
        {
            TogglePanel(PanelView.Tab is PanelTab.DanmakuList or PanelTab.DanmakuSource or PanelTab.Blocked ? PanelTab.Danmaku : PanelView.Tab);
        }
    }

    // ——按钮——

    private void Send(Command command) => engine?.Send(command);

    private void OnBack(object sender, RoutedEventArgs e)
    {
        // 全屏时“返回”先只退出全屏，再按一次才回首页。
        if (window?.IsFullscreen == true)
        {
            window.SetFullscreen(false);
        }
        else
        {
            Send(new Command.Close());
        }
    }

    private void OnPrevious(object sender, RoutedEventArgs e) => Send(new Command.PlayPrevious());

    private void OnNext(object sender, RoutedEventArgs e) => Send(new Command.PlayNext());

    private void OnCancelNext(object sender, RoutedEventArgs e) => Send(new Command.CancelNext());

    private void OnPlayPause(object sender, RoutedEventArgs e) => Send(new Command.TogglePlay());

    private void OnToggleDanmaku(object sender, RoutedEventArgs e) => Send(new Command.ToggleDanmaku());

    private void OnDanmakuSwitched(object sender, RoutedEventArgs e)
    {
        if (!updating && state is not null && DanmakuSwitch.IsOn != state.DanmakuVisible)
        {
            Send(new Command.ToggleDanmaku());
        }
    }

    private void OnVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!updating)
        {
            Send(new Command.SetVolume(e.NewValue));
        }
    }

    private void OnFullscreen(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void OnSkipPart(object sender, RoutedEventArgs e) => Send(new Command.SkipPart());

    private void ToggleFullscreen() => window?.SetFullscreen(!window.IsFullscreen);

    // ——画面上的手势——

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        // 面板开着时画面被 PanelDismiss 盖住，点不到这里。
        Active();
        Focus(FocusState.Pointer);
        tap.Stop();
        tap.Start();
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        tap.Stop();
        ToggleFullscreen();
    }

    private void OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        // 菜单一开指针就看得见了，上下栏一起出来（菜单开着时不收）。
        Active();
        var playing = engine?.Playback.Phase is PlayPhase.Playing or PlayPhase.Buffering;
        var menu = new MenuFlyout();
        menu.Opening += OnFlyoutOpening;
        menu.Closed += OnFlyoutClosed;
        void Add(string text, string glyph, Action act)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        Add(playing ? "暂停" : "播放", playing ? "" : "", () => Send(new Command.TogglePlay()));
        Add("切换全屏", "", ToggleFullscreen);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("打开…", "", () => _ = window?.PickAndOpenAsync());
        Add("返回", "", () => Send(new Command.Close()));
        menu.ShowAt(Gestures, e.GetPosition(Gestures));
    }

    // ——快捷键，按设置里的——

    /// <summary>窗口先收到按键（不管焦点在哪），播放页开着时交给这里。</summary>
    internal void HandleKeyDown(KeyRoutedEventArgs e)
    {
        if (state is null || !state.HasVideo)
        {
            return;
        }
        // 在输入框里打字（搜弹幕、加屏蔽词）时不当快捷键。
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox)
        {
            return;
        }
        // 手动匹配开着：只认 Esc（关掉它）。
        if (Match.Visibility == Visibility.Visible)
        {
            if (e.Key == VirtualKey.Escape)
            {
                Match.Close();
                e.Handled = true;
            }
            return;
        }
        // 面板开着时 Esc 先关面板。
        if (PanelOpen && e.Key == VirtualKey.Escape)
        {
            ClosePanel();
            e.Handled = true;
            return;
        }
        var keys = state.Keys;
        bool Down(VirtualKey key) =>
            InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        var (control, alt, shift) = (Down(VirtualKey.Control), Down(VirtualKey.Menu), Down(VirtualKey.Shift));
        bool Is(string shortcut) => Shortcut.Parse(shortcut)?.Matches(e.Key, control, alt, shift) == true;
        var repeat = e.KeyStatus.WasKeyDown;

        // 快捷键都不叫出上下栏：沉浸时按暂停、音量这些，画面上不该冒出控制栏（开面板的键会连栏一起出来）。
        // 快进键：点一下快进一步，按住是长按快进（默认是同一个键）。
        if (Is(keys.Hold))
        {
            holdSince ??= DateTime.UtcNow;
            if (!holding && (Is(keys.Hold) && !Is(keys.Forward) || DateTime.UtcNow - holdSince > HoldAfter))
            {
                holding = true;
                Send(new Command.SetFast(true));
            }
            e.Handled = true;
            return;
        }
        Command? command = null;
        var volumeStep = 0.0;
        if (Is(keys.Forward)) command = new Command.SeekSteps(1);
        else if (Is(keys.Rewind)) command = new Command.SeekSteps(-1);
        else if (repeat && !Is(keys.Louder) && !Is(keys.Quieter))
        {
            // 除了音量，别的键按住不放时只算一次。
            e.Handled = true;
            return;
        }
        else if (Is(keys.Play)) command = new Command.TogglePlay();
        else if (Is(keys.Previous)) command = new Command.PlayPrevious();
        else if (Is(keys.Next)) command = new Command.PlayNext();
        else if (Is(keys.Skip)) command = new Command.SkipAhead();
        else if (Is(keys.Faster)) command = new Command.NudgeSpeed(0.1);
        else if (Is(keys.Slower)) command = new Command.NudgeSpeed(-0.1);
        else if (Is(keys.NormalSpeed)) command = new Command.SetSpeed(1.0);
        else if (Is(keys.Louder)) (command, volumeStep) = (new Command.NudgeVolume(0.05), 0.05);
        else if (Is(keys.Quieter)) (command, volumeStep) = (new Command.NudgeVolume(-0.05), -0.05);
        else if (Is(keys.Mute)) command = new Command.ToggleMute();
        else if (Is(keys.Danmaku)) command = new Command.ToggleDanmaku();
        else if (Is(keys.Subtitle)) command = new Command.CycleSubtitle();
        else if (Is(keys.Audio)) command = new Command.CycleAudio();
        else if (Is(keys.DanmakuPanel)) TogglePanel(PanelTab.Danmaku);
        else if (Is(keys.Episodes)) TogglePanel(PanelTab.Episodes);
        else if (Is(keys.Info)) TogglePanel(PanelTab.Info);
        else if (Is(keys.Fullscreen)) ToggleFullscreen();
        else if (Is(keys.ExitFullscreen) && window?.IsFullscreen == true) window.SetFullscreen(false);
        else return;

        if (command is not null)
        {
            Send(command);
        }
        // 沉浸时调音量不叫出上下栏，在画面中间提示一下。
        if (volumeStep != 0 && !barsShown)
        {
            ShowVolumeHint(volumeStep);
        }
        e.Handled = true;
    }

    internal void HandleKeyUp(KeyRoutedEventArgs e)
    {
        if (state is null || holdSince is null || Shortcut.Parse(state.Keys.Hold)?.Key != e.Key)
        {
            return;
        }
        holdSince = null;
        if (holding)
        {
            holding = false;
            Send(new Command.SetFast(false));
        }
        else if (state.Keys.Forward == state.Keys.Hold)
        {
            // 没按到长按就松开了：是点了一下快进。
            Send(new Command.SeekSteps(1));
        }
        e.Handled = true;
    }

    // ——音量提示——

    /// <summary>
    /// 画面中间的音量提示：停一秒再淡出（0.2 秒），一直按着就一直在。数值先按这一下算好（和引擎一样截在 0～100%），
    /// 免得新状态到之前闪一下旧的；新状态到了 Update 再按它显示。
    /// </summary>
    private void ShowVolumeHint(double step)
    {
        if (state is null)
        {
            return;
        }
        var volume = Math.Clamp(state.Volume + step, 0, 1);
        ShowVolume((long)Math.Round(volume * 100, MidpointRounding.AwayFromZero));
        VolumeHint.Opacity = 1;
        volumeHint.Stop();
        volumeHint.Start();
    }

    /// <summary>音量提示里的数值和喇叭的声波：音量 0 不画，一半以下一道，一半以上两道。</summary>
    private void ShowVolume(long percent)
    {
        VolumeHintText.Text = $"{percent}%";
        VolumeWaveNear.Visibility = percent > 0 ? Visibility.Visible : Visibility.Collapsed;
        VolumeWaveFar.Visibility = percent >= 50 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HideVolumeHint()
    {
        volumeHint.Stop();
        VolumeHint.Opacity = 0;
    }

    // ——图标——

    private static readonly Dictionary<string, SvgImageSource> Icons = [];

    /// <summary>播放器的细线图标（白色，放在 exe 旁边的 Assets\Icons）。</summary>
    private static Image Icon(string name, double size)
    {
        if (!Icons.TryGetValue(name, out var source))
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", name + ".svg");
            source = new SvgImageSource(new Uri(path));
            Icons[name] = source;
        }
        return new Image { Source = source, Width = size, Height = size };
    }

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    /// <summary>屏幕上的位置，像素（Win32 的 POINT）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out ScreenPoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(ScreenPoint point);

    /// <summary>GetAncestor 的 GA_ROOT：最外层的窗口（WinUI 的内容在里面的子窗口上）。</summary>
    private const uint RootWindow = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    /// <summary>WM_NCHITTEST：问窗口某个屏幕位置在它的哪一部分上。</summary>
    private const uint HitTest = 0x0084;

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
