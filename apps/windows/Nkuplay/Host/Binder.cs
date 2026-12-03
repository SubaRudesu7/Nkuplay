using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using uniffi.nkuplay_protocol;

namespace Nkuplay.Host;

/// <summary>
/// 设置控件和引擎的状态绑在一起：控件被用户改了就发命令，新状态来了就改控件
/// （按状态改控件时不当成用户的操作，免得又发一遍命令）。设置页和播放页面板都用它。
/// </summary>
internal sealed class Binder
{
    private readonly List<Action<State>> updates = [];
    private bool updating;

    public EngineHost? Engine { get; set; }
    public State? State { get; private set; }

    public void Send(Command command) => Engine?.Send(command);

    /// <summary>新状态来了：每个控件按它改一遍。</summary>
    public void Update(State state)
    {
        State = state;
        updating = true;
        try
        {
            foreach (var update in updates)
            {
                update(state);
            }
        }
        finally
        {
            updating = false;
        }
    }

    /// <summary>以后每次状态来了都做一遍；已经有状态时马上做一遍。</summary>
    public void OnUpdate(Action<State> update)
    {
        updates.Add(update);
        if (State is { } state)
        {
            updating = true;
            try
            {
                update(state);
            }
            finally
            {
                updating = false;
            }
        }
    }

    /// <summary>一个开关。</summary>
    public ToggleSwitch Switch(Toggle toggle, Func<State, bool> get)
    {
        var view = new ToggleSwitch
        {
            OnContent = "",
            OffContent = "",
            MinWidth = 0,
            Width = 44,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        view.Toggled += (_, _) =>
        {
            if (!updating && State is { } state && view.IsOn != get(state))
            {
                Send(new Command.SetToggle(toggle, view.IsOn));
            }
        };
        OnUpdate(state => view.IsOn = get(state));
        return view;
    }

    /// <summary>一个滑块和它右边的数值（“10 秒”“70%”）。范围按是哪个数值定。</summary>
    public StackPanel Slider(Amount amount, Func<State, double> get, double width, double valueWidth = 58)
    {
        var (min, max, step, unit) = Range(amount);
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            StepFrequency = step,
            Width = width,
            IsThumbToolTipEnabled = false,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var text = new TextBlock
        {
            Width = valueWidth,
            FontSize = 13,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Style = Ui.Style("SecondaryText"),
        };
        slider.ValueChanged += (_, e) =>
        {
            text.Text = Labels.Number(e.NewValue) + unit;
            if (!updating && State is { } state && Math.Abs(e.NewValue - get(state)) > 0.0001)
            {
                Send(new Command.SetAmount(amount, e.NewValue));
            }
        };
        OnUpdate(state =>
        {
            slider.Value = get(state);
            text.Text = Labels.Number(get(state)) + unit;
        });
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { slider, text },
        };
    }

    /// <summary>滑块的范围、步长和数值后面的单位（和以前 Bern 版的一样）。</summary>
    private static (double Min, double Max, double Step, string Unit) Range(Amount amount) => amount switch
    {
        Amount.Countdown => (3, 30, 1, " 秒"),
        Amount.SkipSeconds => (10, 300, 5, " 秒"),
        Amount.Cache => (32, 1024, 2, " MB"),
        Amount.Opacity => (10, 100, 1, "%"),
        Amount.Size => (18, 64, 1, ""),
        Amount.Outline => (0, 4, 0.5, ""),
        Amount.Area => (25, 100, 5, "%"),
        Amount.ScrollTime => (4, 16, 0.5, " 秒"),
        Amount.Gap => (0, 50, 1, "%"),
        _ => (0, 100, 1, ""),
    };

    /// <summary>“几选一”：灰色胶囊槽里一排格子，选中的一格是浅色块。</summary>
    public Border Segmented<T>(T[] options, Func<T, string> label, Func<State, T> get, Func<T, Command> set)
        where T : struct, Enum
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        Choices(row, options, label, get, set, "Segment");
        return new Border { Child = row, Style = Ui.Style("SegmentTrack") };
    }

    /// <summary>一排小胶囊，只能选一个（播放页面板里的比例、超分、步长）。</summary>
    public Panel Chips<T>(T[] options, Func<T, string> label, Func<State, T> get, Func<T, Command> set)
        where T : struct, Enum
    {
        var row = new WrapPanel { Spacing = 8, LineSpacing = 8 };
        Choices(row, options, label, get, set, "Chip");
        return row;
    }

    private void Choices<T>(Panel row, T[] options, Func<T, string> label, Func<State, T> get,
        Func<T, Command> set, string style) where T : struct, Enum
    {
        var buttons = new List<ToggleButton>();
        foreach (var option in options)
        {
            var button = new ToggleButton
            {
                Content = label(option),
                Style = (Style)Application.Current.Resources[style],
                Tag = option,
            };
            button.Click += (_, _) =>
            {
                // 点了就是选中这一格（再点一下也不取消）。
                foreach (var other in buttons)
                {
                    other.IsChecked = other == button;
                }
                if (State is { } state && !EqualityComparer<T>.Default.Equals(get(state), option))
                {
                    Send(set(option));
                }
            };
            buttons.Add(button);
            row.Children.Add(button);
        }
        OnUpdate(state =>
        {
            foreach (var button in buttons)
            {
                button.IsChecked = EqualityComparer<T>.Default.Equals((T)button.Tag, get(state));
            }
        });
    }

    /// <summary>一个能单独开关的小胶囊（弹幕的滚动、顶部、底部、彩色）。</summary>
    public ToggleButton Chip(Toggle toggle, Func<State, bool> get)
    {
        var button = new ToggleButton
        {
            Content = Labels.Of(toggle),
            Style = (Style)Application.Current.Resources["Chip"],
        };
        button.Click += (_, _) => Send(new Command.SetToggle(toggle, button.IsChecked == true));
        OnUpdate(state => button.IsChecked = get(state));
        return button;
    }

    /// <summary>下拉选择。</summary>
    public ComboBox Combo<T>(T[] options, Func<T, string> label, Func<State, T> get, Func<T, Command> set, double width)
        where T : struct, Enum
    {
        var box = new ComboBox { Width = width, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var option in options)
        {
            box.Items.Add(label(option));
        }
        box.SelectionChanged += (_, _) =>
        {
            if (!updating && box.SelectedIndex >= 0 && State is { } state
                && !EqualityComparer<T>.Default.Equals(get(state), options[box.SelectedIndex]))
            {
                Send(set(options[box.SelectedIndex]));
            }
        };
        OnUpdate(state => box.SelectedIndex = Array.IndexOf(options, get(state)));
        return box;
    }
}
