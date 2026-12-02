//! 列出本地文件夹里有什么。现在只认 `file://` 地址；Android 的 `content://` 文件夹以后
//! 由平台层提供。

use nkuplay_protocol::{file_path, file_url};
use std::collections::HashSet;

/// 文件夹里的一个文件或文件夹。
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Entry {
    /// 它自己的地址。
    pub url: String,
    /// 用户认得的名字。
    pub name: String,
    /// 在列出的文件夹里的位置：[`list`] 是名字，[`walk`] 是一路上的文件夹名加上自己的名字，
    /// 用 `/` 连起来，例如 `Live/01 Intro.mp3`。
    pub path: String,
    pub folder: bool,
}

/// 文件夹套文件夹超过这么深，更深的就不进去了。
const WALK_DEPTH: usize = 64;

/// 文件夹 `url` 里直接有的东西，顺序不定，`path` 是名字。符号链接按它指的东西列出，
/// 指向不存在的链接和名字不是合法 Unicode 的不列。
pub fn list(url: &str) -> Result<Vec<Entry>, String> {
    let path = file_path(url).ok_or_else(|| format!("`{url}` is not a local folder"))?;
    let unavailable = |error: std::io::Error| format!("{}: {error}", path.display());
    if !std::fs::metadata(&path).map_err(unavailable)?.is_dir() {
        return Err(format!("`{url}` is not a folder"));
    }
    let mut entries = Vec::new();
    for entry in std::fs::read_dir(&path).map_err(unavailable)?.flatten() {
        let Ok(name) = entry.file_name().into_string() else {
            continue;
        };
        let Ok(metadata) = std::fs::metadata(entry.path()) else {
            continue;
        };
        entries.push(Entry {
            url: file_url(&entry.path()),
            path: name.clone(),
            name,
            folder: metadata.is_dir(),
        });
    }
    Ok(entries)
}

/// 文件夹 `url` 和它里面各层文件夹里的东西，`path` 是在 `url` 里的位置，文件夹排在它的内容前面。
/// `keep` 先看每一项：它不要的不列，它不要的文件夹也不进去（例如隐藏的）。只有 `url` 本身
/// 必须读得出来，里面读不出的文件夹照样列出、只是没有内容。每个文件夹只进一次，链接再指回来也一样。
pub fn walk(url: &str, mut keep: impl FnMut(&Entry) -> bool) -> Result<Vec<Entry>, String> {
    let top = list(url)?;
    let mut entries = Vec::new();
    let mut seen = HashSet::from([identity(url)]);
    walk_into(top, "", 1, &mut keep, &mut seen, &mut entries);
    Ok(entries)
}

fn walk_into(
    listed: Vec<Entry>,
    prefix: &str,
    depth: usize,
    keep: &mut impl FnMut(&Entry) -> bool,
    seen: &mut HashSet<String>,
    entries: &mut Vec<Entry>,
) {
    for mut entry in listed {
        if !prefix.is_empty() {
            entry.path = format!("{prefix}/{}", entry.path);
        }
        if !keep(&entry) {
            continue;
        }
        let inside = (entry.folder && depth < WALK_DEPTH && seen.insert(identity(&entry.url)))
            .then(|| list(&entry.url).ok())
            .flatten();
        let path = entry.path.clone();
        entries.push(entry);
        if let Some(inside) = inside {
            walk_into(inside, &path, depth + 1, keep, seen, entries);
        }
    }
}

/// 区分两个文件夹靠的东西：真实路径，这样链接指回来也认得出。
fn identity(url: &str) -> String {
    file_path(url)
        .and_then(|path| std::fs::canonicalize(path).ok())
        .map(|path| path.to_string_lossy().into_owned())
        .unwrap_or_else(|| url.to_string())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_walk_goes_into_folders_it_keeps() {
        let root = std::env::temp_dir().join(format!("nkuplay-walk-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&root);
        std::fs::create_dir_all(root.join("S1/.hidden")).unwrap();
        std::fs::write(root.join("S1/01.mkv"), b"").unwrap();
        std::fs::write(root.join("S1/.hidden/x.mkv"), b"").unwrap();
        std::fs::write(root.join("a b.mp4"), b"").unwrap();
        let mut found: Vec<String> = walk(&file_url(&root), |e| !e.name.starts_with('.'))
            .unwrap()
            .into_iter()
            .map(|e| e.path)
            .collect();
        found.sort();
        assert_eq!(found, ["S1", "S1/01.mkv", "a b.mp4"]);
        std::fs::remove_dir_all(&root).unwrap();
    }
}
