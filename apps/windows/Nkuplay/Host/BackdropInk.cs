using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Host;

/// <summary>
/// 直接压在页面底（白底或用户的背景图）上的字用什么颜色：设置里的“字体颜色”（定稿 design/library/lib2-a-fontcolor-*.png）。
/// 默认跟着主题；黑色是黑字带一圈淡白光，白色是白字带深色阴影，花哨的图上也认得出。光和阴影按字的形状画（合成层的 DropShadow）。
/// 首页、媒体库、新番时间表和标题栏用它；玻璃胶囊里的字不归它管。
/// </summary>
internal static class BackdropInk
{
    /// <summary>画过光或阴影的格子，同一格只画一次。</summary>
    private static readonly ConditionalWeakTable<FrameworkElement, object> shaded = new();
    /// <summary>
    /// 显示着的光和阴影各自登记的“按现在的字体颜色重配”。格子从界面上拿掉时取消登记，放回来时再登记。
    /// （不能只记着阴影的弱引用：合成层对象的托管包装会被回收，阴影却还在，就再也改不到它了。）
    /// </summary>
    private static event Action? Restyle;

    /// <summary>现在的字体颜色。</summary>
    public static FontColor Color { get; private set; } = FontColor.Auto;

    /// <summary>按设置换颜色，已经画上的光和阴影跟着换；字色由各页在更新时按 <see cref="Color"/> 重配。</summary>
    public static void Use(FontColor color)
    {
        if (color == Color)
        {
            return;
        }
        Color = color;
        Restyle?.Invoke();
    }

    /// <summary>主要的字（番名、标题）；默认时用页面按主题配的 <paramref name="auto"/>。</summary>
    public static Brush Main(Brush auto) => Color switch
    {
        FontColor.Black => new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x1D, 0x1D, 0x1F)),
        FontColor.White => new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)),
        _ => auto,
    };

    /// <summary>次要的灰字（集数、日期）：黑色时 #424245，白色时 80% 的白。</summary>
    public static Brush Sub(Brush auto) => Color switch
    {
        FontColor.Black => new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x42, 0x42, 0x45)),
        FontColor.White => new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
        _ => auto,
    };

    /// <summary>标题栏窗口按钮的字色：默认时为空（跟着主题）。</summary>
    public static Windows.UI.Color? Caption => Color switch
    {
        FontColor.Black => Windows.UI.Color.FromArgb(0xFF, 0x1D, 0x1D, 0x1F),
        FontColor.White => Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        _ => null,
    };

    /// <summary>
    /// 把 <paramref name="text"/> 包进一格，下面垫着它的光或阴影；返回那一格，放在原来字的位置
    /// （字的外边距、对齐、所在行列都挪到格上）。
    /// </summary>
    public static Grid Shade(TextBlock text)
    {
        var host = new Border();
        var cell = new Grid
        {
            Margin = text.Margin,
            HorizontalAlignment = text.HorizontalAlignment,
            VerticalAlignment = text.VerticalAlignment,
            Children = { host },
        };
        Grid.SetRow(cell, Grid.GetRow(text));
        Grid.SetColumn(cell, Grid.GetColumn(text));
        text.Margin = new Thickness(0);
        cell.Children.Add(text);
        Attach(host, text);
        return cell;
    }

    /// <summary>
    /// 给 <paramref name="text"/> 画光或阴影，画在 <paramref name="host"/> 上（两者在同一格，host 在下面）。
    /// 两层：黑字的白光是模糊 6 和 2 两圈叠起来（同效果图），白字的阴影只用第一层。
    /// </summary>
    public static void Attach(FrameworkElement host, TextBlock text)
    {
        if (shaded.TryGetValue(host, out _))
        {
            return;
        }
        shaded.Add(host, new object());
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        var mask = text.GetAlphaMask();
        var layers = compositor.CreateContainerVisual();
        layers.RelativeSizeAdjustment = Vector2.One;
        var shadows = new DropShadow[2];
        for (var i = 0; i < shadows.Length; i++)
        {
            shadows[i] = compositor.CreateDropShadow();
            shadows[i].Mask = mask;
            var sprite = compositor.CreateSpriteVisual();
            sprite.Shadow = shadows[i];
            sprite.RelativeSizeAdjustment = Vector2.One;
            layers.Children.InsertAtTop(sprite);
        }
        ElementCompositionPreview.SetElementChildVisual(host, layers);
        void Apply() => Style(shadows[0], shadows[1]);
        Apply();
        Restyle += Apply;
        host.Loaded += (_, _) =>
        {
            Restyle -= Apply;
            Restyle += Apply;
            Apply();
        };
        host.Unloaded += (_, _) => Restyle -= Apply;
    }

    /// <summary>XAML 里摆好的“一格：垫底的 Border + 字”：格子加载时画上（ItemsRepeater 的卡片用）。</summary>
    public static void OnShadedLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Panel { Children: [FrameworkElement host, TextBlock text, ..] })
        {
            Attach(host, text);
        }
    }

    /// <summary>黑字：白光两圈（模糊 6、95%，模糊 2、90%，不偏移）；白字：向下 1、模糊 3、60% 的黑影；默认没有。</summary>
    private static void Style(DropShadow first, DropShadow second)
    {
        var (color, blurA, opacityA, offsetA, blurB, opacityB) = Color switch
        {
            FontColor.Black => (Microsoft.UI.Colors.White, 6f, 0.95f, Vector3.Zero, 2f, 0.9f),
            FontColor.White => (Microsoft.UI.Colors.Black, 3f, 0.6f, new Vector3(0, 1, 0), 0f, 0f),
            _ => (Microsoft.UI.Colors.Black, 0f, 0f, Vector3.Zero, 0f, 0f),
        };
        first.Color = color;
        first.BlurRadius = blurA;
        first.Opacity = opacityA;
        first.Offset = offsetA;
        second.Color = color;
        second.BlurRadius = blurB;
        second.Opacity = opacityB;
        second.Offset = Vector3.Zero;
    }
}
