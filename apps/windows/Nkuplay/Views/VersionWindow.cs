using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nkuplay.Host;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Views;

/// <summary>
/// 选择版本的小窗口（定稿 design/details-page/dup-1.png）：详情页点了有几个字幕组版本的一集时弹出，
/// 和账号窗口一样的小窗口。“第 1 话”下面每个版本一张卡片（单选圈、字幕组、“简体 · MP4 · 182 MB”），
/// 圈着的是上次放的那个；点哪个就关掉窗口、放哪个。× 或 Esc 就不放。详情页关了也跟着关。
/// </summary>
internal sealed partial class VersionWindow : SmallWindow
{
    private const double WindowWidth = 360;

    private readonly EngineHost engine;
    private bool closed;
    /// <summary>已经选了一个、发出去放了（点一下会先后来“选中”和“点击”，只放一次）。</summary>
    private bool played;

    internal VersionWindow(EngineHost engine, Window owner, bool dark, DetailVersions episode)
        : base(owner, dark, WindowWidth)
    {
        this.engine = engine;
        Heading = "选择版本";
        Closed += (_, _) => closed = true;
        var page = new StackPanel { Padding = new Thickness(16, 2, 16, 16), Spacing = 4 };
        page.Children.Add(new TextBlock
        {
            Text = $"第 {episode.Number} 话",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 6),
        });
        foreach (var option in episode.Options)
        {
            page.Children.Add(Option(episode, option));
        }
        Body.Child = page;
        Fit(WindowWidth);
    }

    /// <summary>详情页关了（比如回了首页）就关掉。</summary>
    internal void Update(State state)
    {
        if (!closed && !state.DetailOpen)
        {
            Close();
        }
    }

    private void Play(DetailVersion option)
    {
        if (played || closed)
        {
            return;
        }
        played = true;
        engine.Send(new Command.OpenFile(option.Source));
        Close();
    }

    /// <summary>一个版本：半透明的白卡片（一圈淡边），左边单选圈，右边字幕组（加粗）和下面一行灰字；整张卡都能点。</summary>
    private Border Option(DetailVersions episode, DetailVersion option)
    {
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock { Text = option.Group, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (option.Note != "")
        {
            text.Children.Add(new TextBlock { Text = option.Note, FontSize = 12, Foreground = Sub(), TextTrimming = TextTrimming.CharacterEllipsis });
        }
        var radio = new RadioButton
        {
            Content = text,
            GroupName = $"episode-{episode.Id}",
            IsChecked = option.Chosen,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
            Padding = new Thickness(12, 0, 0, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(radio, option.Group);
        // 点了（包括圈着的那个）、或用键盘和读屏软件选中了，就放它。
        radio.Click += (_, _) => Play(option);
        radio.Checked += (_, _) => Play(option);
        return new Border
        {
            Child = radio,
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = Dark ? Brush(0x14, 0xFF, 0xFF, 0xFF) : Brush(0x0F, 0, 0, 0),
            Background = Dark ? Brush(0x0F, 0xFF, 0xFF, 0xFF) : Brush(0x8C, 0xFF, 0xFF, 0xFF),
        };
    }
}
