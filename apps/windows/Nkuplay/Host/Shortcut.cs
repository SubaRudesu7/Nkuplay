using Windows.System;

namespace Nkuplay.Host;

/// <summary>
/// 设置里存的快捷键（例如 <c>shift+right</c>，写法见 core 的 <c>shortcut</c>）和按下的键对不对得上。
/// <c>cmd</c> 在 Windows 上就是 Ctrl。
/// </summary>
internal readonly record struct Shortcut(VirtualKey Key, bool Control, bool Alt, bool Shift)
{
    /// <summary>读一个快捷键；空的或认不出的为空。</summary>
    public static Shortcut? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var parts = text.Split('+');
        var modifiers = parts[..^1];
        var key = KeyOf(parts[^1]);
        if (key is null)
        {
            return null;
        }
        return new Shortcut(
            key.Value,
            modifiers.Contains("cmd") || modifiers.Contains("ctrl"),
            modifiers.Contains("alt"),
            modifiers.Contains("shift"));
    }

    /// <summary>
    /// 按下的键写成设置里的写法（设置页录快捷键用）；修饰键本身、认不出的键为空。
    /// Ctrl 写成 <c>cmd</c>：各平台上“主修饰键”的意思，苹果上是 Command。
    /// </summary>
    public static string? Format(VirtualKey key, bool control, bool alt, bool shift)
    {
        var name = NameOf(key);
        if (name is null)
        {
            return null;
        }
        var parts = new List<string>();
        if (control) parts.Add("cmd");
        if (alt) parts.Add("alt");
        if (shift) parts.Add("shift");
        parts.Add(name);
        return string.Join("+", parts);
    }

    private static string? NameOf(VirtualKey key)
    {
        if (key is >= VirtualKey.A and <= VirtualKey.Z)
        {
            return ((char)('a' + (key - VirtualKey.A))).ToString();
        }
        if (key is >= VirtualKey.Number0 and <= VirtualKey.Number9)
        {
            return ((char)('0' + (key - VirtualKey.Number0))).ToString();
        }
        if (key is >= VirtualKey.NumberPad0 and <= VirtualKey.NumberPad9)
        {
            return ((char)('0' + (key - VirtualKey.NumberPad0))).ToString();
        }
        return key switch
        {
            VirtualKey.Space => "space",
            VirtualKey.Escape => "escape",
            VirtualKey.Enter => "return",
            VirtualKey.Tab => "tab",
            VirtualKey.Delete => "delete",
            VirtualKey.Up => "up",
            VirtualKey.Down => "down",
            VirtualKey.Left => "left",
            VirtualKey.Right => "right",
            VirtualKey.Home => "home",
            VirtualKey.End => "end",
            VirtualKey.PageUp => "pageup",
            VirtualKey.PageDown => "pagedown",
            (VirtualKey)186 => ";",
            (VirtualKey)187 => "=",
            (VirtualKey)188 => ",",
            (VirtualKey)189 => "-",
            (VirtualKey)190 => ".",
            (VirtualKey)191 => "/",
            (VirtualKey)192 => "`",
            (VirtualKey)219 => "[",
            (VirtualKey)220 => "\\",
            (VirtualKey)221 => "]",
            (VirtualKey)222 => "'",
            _ => null,
        };
    }

    /// <summary>这次按键是不是这个快捷键。</summary>
    public bool Matches(VirtualKey key, bool control, bool alt, bool shift) =>
        key == Key && control == Control && alt == Alt && shift == Shift;

    private static VirtualKey? KeyOf(string name) => name switch
    {
        "space" => VirtualKey.Space,
        "escape" => VirtualKey.Escape,
        "return" => VirtualKey.Enter,
        "tab" => VirtualKey.Tab,
        "delete" => VirtualKey.Delete,
        "up" => VirtualKey.Up,
        "down" => VirtualKey.Down,
        "left" => VirtualKey.Left,
        "right" => VirtualKey.Right,
        "home" => VirtualKey.Home,
        "end" => VirtualKey.End,
        "pageup" => VirtualKey.PageUp,
        "pagedown" => VirtualKey.PageDown,
        { Length: 1 } => CharKey(name[0]),
        _ => null,
    };

    /// <summary>一个可打印字符在美式键盘上是哪个键。</summary>
    private static VirtualKey? CharKey(char c) => c switch
    {
        >= 'a' and <= 'z' => VirtualKey.A + (c - 'a'),
        >= '0' and <= '9' => VirtualKey.Number0 + (c - '0'),
        ';' => (VirtualKey)186,
        '=' => (VirtualKey)187,
        ',' => (VirtualKey)188,
        '-' => (VirtualKey)189,
        '.' => (VirtualKey)190,
        '/' => (VirtualKey)191,
        '`' => (VirtualKey)192,
        '[' => (VirtualKey)219,
        '\\' => (VirtualKey)220,
        ']' => (VirtualKey)221,
        '\'' => (VirtualKey)222,
        _ => null,
    };
}
