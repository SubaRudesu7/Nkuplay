using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace Nkuplay.Host;

/// <summary>
/// 首页、媒体库、新番时间表共用的玻璃块（定稿 *-custom-plain.png）：浅色调淡亚克力
/// （rgba(243,243,243,.6) + 模糊 + 噪点），一圈 55% 的白描边，下面一层淡投影；深色主题换成深色的。
/// 白底上只看得出描边和投影，换了背景图才透出模糊的图。
/// 亚克力画在一个圆角矩形上；投影是只画在外面的一张图（见 <see cref="Shadows.Outside"/>）。
/// </summary>
[ContentProperty(Name = nameof(Child))]
public sealed partial class GlassBox : Grid
{
    private readonly Rectangle glass = new();
    private readonly Border rim = new() { BorderThickness = new Thickness(1) };
    /// <summary>外面的投影（一张图，第 0 个孩子）；按大小和主题重做。</summary>
    private Canvas? shadow;
    private (double, double, bool) shadowFor;

    public GlassBox()
    {
        Children.Add(glass);
        Children.Add(rim);
        Loaded += (_, _) => Paint();
        ActualThemeChanged += (_, _) => Paint();
        SizeChanged += (_, _) => Drop();
    }

    /// <summary>圆角半径。</summary>
    public double Radius
    {
        get => glass.RadiusX;
        set
        {
            glass.RadiusX = value;
            glass.RadiusY = value;
            rim.CornerRadius = new CornerRadius(value);
        }
    }

    /// <summary>描边以内的留白。</summary>
    public Thickness Inner
    {
        get => rim.Padding;
        set => rim.Padding = value;
    }

    public UIElement? Child
    {
        get => rim.Child;
        set => rim.Child = value;
    }

    private void Paint()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        glass.Fill = Fill(dark);
        rim.BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF));
        Drop();
    }

    /// <summary>外面的投影：0 8px 24px，浅色 8% 的黑，深色 30%。只画在块外面，不把玻璃压暗。</summary>
    private void Drop()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        var key = (Math.Round(ActualWidth), Math.Round(ActualHeight), dark);
        if (ActualWidth < 1 || ActualHeight < 1 || key == shadowFor)
        {
            return;
        }
        shadowFor = key;
        if (shadow is not null)
        {
            Children.Remove(shadow);
        }
        shadow = Shadows.Outside(ActualWidth, ActualHeight, Radius, 24, 8, dark ? 0.3 : 0.08);
        Children.Insert(0, shadow);
    }

    /// <summary>玻璃的亚克力：和设置页一样，底色浓度 0、亮度浓度 0.6。</summary>
    public static Brush Fill(bool dark) => new AcrylicBrush
    {
        TintColor = dark ? Color.FromArgb(0xFF, 0x1C, 0x1C, 0x1C) : Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3),
        TintOpacity = 0,
        TintLuminosityOpacity = 0.6,
        FallbackColor = dark ? Color.FromArgb(0xF2, 0x1C, 0x1C, 0x1C) : Color.FromArgb(0xF2, 0xF3, 0xF3, 0xF3),
    };
}
