using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Nkuplay.Host;

/// <summary>
/// 设置页和播放页面板在代码里搭界面用的小零件：卡片、一行行、分隔线、小标题、键帽。
/// 颜色都用 App.xaml 里的样式给，深浅主题跟着元素自己走。
/// </summary>
internal static class Ui
{
    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    /// <summary>白底圆角的一张卡片，里面的行之间画分隔线。</summary>
    public static Border Card(params UIElement[] rows) => Card(new Thickness(0), rows);

    public static Border Card(Thickness padding, params UIElement[] rows)
    {
        var stack = new StackPanel();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0)
            {
                stack.Children.Add(Divider());
            }
            stack.Children.Add(rows[i]);
        }
        return new Border { Style = Style("Card"), Child = stack, Padding = padding };
    }

    public static Border Divider() => new() { Style = Style("RowDivider") };

    /// <summary>一行：左边名字，右边一个控件。</summary>
    public static Grid Row(string label, UIElement? right, double height = 48, double paddingX = 16)
    {
        var grid = new Grid { Height = height, Padding = new Thickness(paddingX, 0, paddingX, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(Text(label));
        if (right is FrameworkElement element)
        {
            element.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(element, 1);
            grid.Children.Add(element);
        }
        return grid;
    }

    public static TextBlock Text(string text, double size = 14, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>灰色的小字。</summary>
    public static TextBlock Secondary(string text, double size = 13) => new()
    {
        Text = text,
        Style = Style("SecondaryText"),
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>一组卡片上面的小标题（粗体，贴着下沿）。</summary>
    public static FrameworkElement Section(string title) => new Grid
    {
        Height = 34,
        Children =
        {
            new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom },
        },
    };

    public static FontIcon Glyph(string glyph, double size = 14) => new() { Glyph = glyph, FontSize = size };

    /// <summary>快捷键的键帽一排，例如“Shift”“←”；没有按键时写“无”。</summary>
    public static StackPanel KeyCaps(string keys)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        var caps = Labels.KeyCaps(keys);
        if (caps.Length == 0)
        {
            row.Children.Add(Secondary("无", 12));
        }
        foreach (var cap in caps)
        {
            row.Children.Add(Cap(cap));
        }
        return row;
    }

    public static Border Cap(string text) => new()
    {
        Style = Style("KeyCap"),
        Child = new TextBlock { Text = text, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
    };
}
