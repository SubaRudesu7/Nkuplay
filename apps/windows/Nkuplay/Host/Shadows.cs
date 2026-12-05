using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using System.Runtime.InteropServices.WindowsRuntime;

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

    /// <summary>做好的外投影图，按大小和参数缓存。</summary>
    private static readonly Dictionary<(int, int, double, double, double, double), (WriteableBitmap Bitmap, int Margin)> outside = [];

    /// <summary>
    /// 只画在块外面的投影（效果图里 box-shadow 的样子），给半透明的玻璃用：合成层的投影会垫在整块下面，
    /// 透过玻璃把里面压暗。投影是算好的一张图，中间挖掉块本身，按九宫格拉伸到块的大小；
    /// 返回的是一块不占地方的画布，放在块下面同一格里，图从块的左上角往外伸出去。
    /// 块越大越省：图只有 max(圆角两倍, 模糊三倍)那么大，边上拉伸。
    /// </summary>
    public static Canvas Outside(double width, double height, double radius, double blur, double offsetY, double opacity)
    {
        // 拉伸的那一段要离两头的圆角够远，模糊才和一条直边一样；块本身比这小就按块的大小算。
        var sigma = blur / 2;
        var full = (int)Math.Ceiling(Math.Max(2 * radius, sigma * 6)) + 2;
        var coreW = Math.Max(2, Math.Min(full, (int)Math.Floor(width)));
        var coreH = Math.Max(2, Math.Min(full, (int)Math.Floor(height)));
        var key = (coreW, coreH, radius, blur, offsetY, opacity);
        if (!outside.TryGetValue(key, out var made))
        {
            made = Paint(coreW, coreH, radius, sigma, offsetY, opacity);
            outside[key] = made;
        }
        var margin = made.Margin;
        // 图要按块的大小拉伸，又不能让块跟着它变大（铺满的图会要走所有能给的地方），所以放在画布上、写死大小。
        var image = new Image
        {
            Source = made.Bitmap,
            Stretch = Stretch.Fill,
            Width = width + 2 * margin,
            Height = height + 2 * margin,
            NineGrid = new Thickness(margin + coreW / 2 - 1, margin + coreH / 2 - 1, margin + coreW - coreW / 2 - 1, margin + coreH - coreH / 2 - 1),
        };
        Canvas.SetLeft(image, -margin);
        Canvas.SetTop(image, -margin);
        return new Canvas
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { image },
        };
    }

    private static (WriteableBitmap, int) Paint(int coreW, int coreH, double radius, double sigma, double offsetY, double opacity)
    {
        var margin = (int)Math.Ceiling(sigma * 3 + Math.Abs(offsetY));
        var w = coreW + 2 * margin;
        var h = coreH + 2 * margin;
        var r = Math.Min(radius, Math.Min(coreW, coreH) / 2.0);
        // 往下挪了的块形状，模糊；再乘上没挪的块以外的部分。
        var shape = new double[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                shape[y * w + x] = Cover(x + 0.5 - margin, y + 0.5 - margin - offsetY, coreW, coreH, r);
            }
        }
        var blurred = Blur(Blur(shape, w, h, sigma, true), w, h, sigma, false);
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var hole = Cover(x + 0.5 - margin, y + 0.5 - margin, coreW, coreH, r);
                var alpha = blurred[y * w + x] * opacity * (1 - hole);
                // 黑色，预乘以后只有透明度。
                pixels[(y * w + x) * 4 + 3] = (byte)Math.Clamp(Math.Round(alpha * 255), 0, 255);
            }
        }
        var bitmap = new WriteableBitmap(w, h);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(pixels, 0, pixels.Length);
        }
        bitmap.Invalidate();
        return (bitmap, margin);
    }

    /// <summary>一个像素中心 (x, y) 落在 w×h、圆角 r 的块里多少（边上抗锯齿，0 到 1）。</summary>
    private static double Cover(double x, double y, double w, double h, double r)
    {
        var dx = Math.Max(Math.Max(r - x, x - (w - r)), 0);
        var dy = Math.Max(Math.Max(r - y, y - (h - r)), 0);
        double outsideBy;
        if (dx > 0 && dy > 0)
        {
            outsideBy = Math.Sqrt(dx * dx + dy * dy) - r;
        }
        else
        {
            outsideBy = Math.Max(Math.Max(-x, x - w), Math.Max(-y, y - h));
        }
        return Math.Clamp(0.5 - outsideBy, 0, 1);
    }

    /// <summary>横着或竖着做一遍高斯模糊。</summary>
    private static double[] Blur(double[] source, int w, int h, double sigma, bool across)
    {
        var reach = (int)Math.Ceiling(sigma * 3);
        var kernel = new double[reach * 2 + 1];
        var sum = 0.0;
        for (var i = -reach; i <= reach; i++)
        {
            kernel[i + reach] = Math.Exp(-i * i / (2 * sigma * sigma));
            sum += kernel[i + reach];
        }
        var result = new double[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var total = 0.0;
                for (var i = -reach; i <= reach; i++)
                {
                    var sx = across ? x + i : x;
                    var sy = across ? y : y + i;
                    if (sx >= 0 && sx < w && sy >= 0 && sy < h)
                    {
                        total += source[sy * w + sx] * kernel[i + reach];
                    }
                }
                result[y * w + x] = total / sum;
            }
        }
        return result;
    }
}
