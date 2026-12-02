//! 快捷键的写法：修饰键 `cmd`（苹果系统上是 Command，其他系统上是 Control）、`ctrl`、
//! `alt`、`shift`，后面跟一个键，用 `+` 连起来，例如 `cmd+k`、`space`。设置里存的就是这种写法，
//! 各平台的界面按同样的规则读。

/// 除了一个可打印字符，还能写的键。
pub const KEYS: &[&str] = &[
    "space", "escape", "return", "tab", "delete", "up", "down", "left", "right", "home", "end",
    "pageup", "pagedown",
];

const MODIFIERS: [&str; 4] = ["cmd", "ctrl", "alt", "shift"];

/// 把快捷键整理成标准写法：修饰键按 `cmd`、`ctrl`、`alt`、`shift` 的顺序，最后是一个键
/// （小写的可打印字符或 [`KEYS`] 里的一个）。大小写和 `+` 两边的空格不要紧，
/// 所以 `"Shift + Cmd + K"` 是 `"cmd+shift+k"`。写错时给出原因。
pub fn parse(text: &str) -> Result<String, String> {
    let parts: Vec<String> = text
        .split('+')
        .map(|part| part.trim().to_lowercase())
        .collect();
    let (key, modifiers) = parts.split_last().ok_or("an empty shortcut")?;
    let mut ordered = Vec::new();
    for wanted in MODIFIERS {
        match modifiers.iter().filter(|m| *m == wanted).count() {
            0 => {}
            1 => ordered.push(wanted.to_string()),
            _ => return Err(format!("`{wanted}` is written twice")),
        }
    }
    if let Some(other) = modifiers.iter().find(|m| !MODIFIERS.contains(&m.as_str())) {
        return Err(format!(
            "`{other}` is not a modifier; use cmd, ctrl, alt or shift"
        ));
    }
    let printable = key.chars().count() == 1
        && key
            .chars()
            .all(|c| c.is_ascii_graphic() && !c.is_ascii_uppercase());
    if !printable && !KEYS.contains(&key.as_str()) {
        return Err(format!(
            "`{key}` is not a key; use one character or one of {}",
            KEYS.join(", ")
        ));
    }
    ordered.push(key.clone());
    Ok(ordered.join("+"))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_shortcut_is_written_one_way() {
        assert_eq!(parse("Shift + Cmd + K").as_deref(), Ok("cmd+shift+k"));
        assert_eq!(parse("space").as_deref(), Ok("space"));
        assert_eq!(parse(" shift+Right ").as_deref(), Ok("shift+right"));
    }

    #[test]
    fn a_wrong_shortcut_says_why() {
        assert!(parse("shift+shift+k").is_err());
        assert!(parse("super+k").is_err());
        assert!(parse("f13").is_err());
        assert!(parse("").is_err());
    }
}
