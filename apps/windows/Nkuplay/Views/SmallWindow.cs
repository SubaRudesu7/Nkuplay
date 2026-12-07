using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nkuplay.Host;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;

namespace Nkuplay.Views;

/// <summary>
/// 浮在主窗口上的小窗口（账号、选择版本）：单独一个窗口，居中在主窗口上，宽度定死、高度贴着内容，底是调淡的亚克力。
/// 顶上一行是标题、空处拖动、右边 ×；Esc 关掉。没有系统的标题栏和窗口按钮，不在任务栏和 Alt+Tab 里，跟着主窗口。
/// 内容放进 <see cref="Body"/>，换了内容调 <see cref="Fit"/>。
/// </summary>
internal abstract partial class SmallWindow : Window
{
    protected static readonly SolidColorBrush Clear = Brush(0, 0, 0, 0);

    private readonly Window owner;
    private readonly Grid root = new();
    private readonly TextBlock heading = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    private readonly Border dragArea = new() { Background = Clear };
    /// <summary>现在的宽度，和内容要的高度。</summary>
    private double width;
    private double content;
    /// <summary>改了外框、还在等页面跟着变大小：这时页面的大小还是旧的，不能拿来算。</summary>
    private bool resizing;

    protected SmallWindow(Window owner, bool dark, double width)
    {
        this.owner = owner;
        this.width = width;
        Dark = dark;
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
        Grid.SetRow(Body, 1);
        root.Children.Add(Body);
        root.KeyDown += OnKey;
        // 按钮的模板套上以前量出来的高度不准：内容排好以后按实际的高度再调一次。
        Body.SizeChanged += (_, e) =>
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

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        SetWindowLongPtr(WinRT.Interop.WindowNative.GetWindowHandle(this), -8, WinRT.Interop.WindowNative.GetWindowHandle(owner));
    }

    /// <summary>深色主题（打开时按主窗口定）。</summary>
    protected bool Dark { get; }

    /// <summary>标题栏那一行左边的字。</summary>
    protected string Heading
    {
        get => heading.Text;
        set => heading.Text = value;
    }

    /// <summary>标题栏下面的内容。</summary>
    protected Border Body { get; } = new();

    /// <summary>换了内容以后：宽度定死，高度贴着内容，居中在主窗口上。</summary>
    protected void Fit(double width)
    {
        this.width = width;
        Body.Measure(new Size(width, double.PositiveInfinity));
        content = Body.DesiredSize.Height;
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

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    protected static SolidColorBrush Brush(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));

    /// <summary>次要的灰字。</summary>
    protected SolidColorBrush Sub() => Dark ? Brush(0xFF, 0x98, 0x98, 0x9D) : Brush(0xFF, 0x6E, 0x6E, 0x73);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
}
