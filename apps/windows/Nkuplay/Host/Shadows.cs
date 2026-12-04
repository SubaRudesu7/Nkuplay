using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Shapes;

namespace Nkuplay.Host;

/// <summary>
/// 投影（效果图里的 box-shadow、text-shadow）：用合成层的 DropShadow 画在一个垫在下面、一样大的元素上。
/// 文字和图形按它们自己的形状投影，别的按矩形。
/// </summary>
internal static class Shadows
{
    /// <summary>给 <paramref name="target"/> 投影，画在 <paramref name="host"/> 上（两者叠在一起，host 在下面）。</summary>
    public static void Drop(FrameworkElement host, UIElement target, float blur, float offsetY, float opacity)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        var shadow = compositor.CreateDropShadow();
        shadow.BlurRadius = blur;
        shadow.Offset = new Vector3(0, offsetY, 0);
        shadow.Color = Colors.Black;
        shadow.Opacity = opacity;
        shadow.Mask = target switch
        {
            TextBlock text => text.GetAlphaMask(),
            Shape shape => shape.GetAlphaMask(),
            _ => null,
        };
        var visual = compositor.CreateSpriteVisual();
        visual.Shadow = shadow;
        visual.RelativeSizeAdjustment = Vector2.One;
        ElementCompositionPreview.SetElementChildVisual(host, visual);
    }

    /// <summary>
    /// 把 <paramref name="target"/> 包进一格，下面垫着它的投影。
    /// 带圆角的块（胶囊、圆角海报）按矩形投影会在圆角外露出方角的灰影，
    /// 所以把它的底色挪到一个一样大的圆角矩形上，投影按这个圆角矩形的形状画。
    /// </summary>
    public static Grid Under(FrameworkElement target, float blur, float offsetY, float opacity)
    {
        var host = new Border
        {
            Width = target.Width,
            Height = target.Height,
            HorizontalAlignment = target.HorizontalAlignment,
            VerticalAlignment = target.VerticalAlignment,
        };
        var cell = new Grid { Children = { host } };
        UIElement shape = target;
        if (target is Border { Background: { } fill } box && box.CornerRadius.TopLeft > 0)
        {
            var round = new Rectangle
            {
                Width = target.Width,
                Height = target.Height,
                HorizontalAlignment = target.HorizontalAlignment,
                VerticalAlignment = target.VerticalAlignment,
                RadiusX = box.CornerRadius.TopLeft,
                RadiusY = box.CornerRadius.TopLeft,
                Fill = fill,
            };
            // 底色留一层透明，块照样点得到。
            box.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Colors.Transparent);
            cell.Children.Add(round);
            shape = round;
        }
        cell.Children.Add(target);
        Drop(host, shape, blur, offsetY, opacity);
        return cell;
    }
}
