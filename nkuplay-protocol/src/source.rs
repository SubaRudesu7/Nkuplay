//! 媒体的位置（`file://` 或 `http(s)://` 地址），以及读本地文件要用的几个小工具。
//! 地址里的路径按 UTF-8 百分号编码，Windows 上
//! `file:///C:/dir/a%20b.mkv` 是 `C:\dir\a b.mkv`，`file://server/share/x` 是共享 `\\server\share\x`。

use crate::CommandError;
use serde::{Deserialize, Serialize};
use std::io::{self, Read, Seek, SeekFrom};
use std::path::{Path, PathBuf};

/// 能播放、能读的一个东西：一个 `file://` 或 `http(s)://` 地址。
#[derive(Clone, Debug, Default, PartialEq, Eq, Hash, Serialize, Deserialize)]
#[serde(transparent)]
#[cfg_attr(feature = "ffi", derive(uniffi::Record))]
pub struct MediaSource {
    pub url: String,
}

impl MediaSource {
    pub fn new(url: impl Into<String>) -> Self {
        Self { url: url.into() }
    }

    /// 本地路径的 `file://` 地址。文件存在时先解开相对路径和 `..`。
    pub fn file(path: impl AsRef<Path>) -> Self {
        let path = path.as_ref();
        let path = std::fs::canonicalize(path).unwrap_or_else(|_| path.to_path_buf());
        Self {
            url: file_url(&path),
        }
    }

    /// 用户认得的名字：本地路径或网址的最后一段；没有时为空。
    pub fn file_name(&self) -> Option<String> {
        name(&self.url)
    }

    /// 打开来读。只能读本地文件：网址是 `unreadable_source`，
    /// 文件不在了或读不了是 `source_unavailable`。会阻塞。
    pub fn open(&self) -> Result<SourceFile, CommandError> {
        open(&self.url)
    }
}

/// 打开来读的一个文件，带着打开时的长度。
pub struct SourceFile {
    reader: Box<dyn ReadSeek>,
    len: u64,
}

/// [`SourceFile`] 读的东西。
pub trait ReadSeek: Read + Seek + Send {}

impl<T: Read + Seek + Send> ReadSeek for T {}

impl SourceFile {
    pub fn new(reader: impl Read + Seek + Send + 'static, len: u64) -> Self {
        Self {
            reader: Box::new(reader),
            len,
        }
    }

    /// 打开时有多少字节。
    pub fn len(&self) -> u64 {
        self.len
    }

    pub fn is_empty(&self) -> bool {
        self.len == 0
    }
}

impl Read for SourceFile {
    fn read(&mut self, buf: &mut [u8]) -> io::Result<usize> {
        self.reader.read(buf)
    }
}

impl Seek for SourceFile {
    fn seek(&mut self, position: SeekFrom) -> io::Result<u64> {
        self.reader.seek(position)
    }
}

impl std::fmt::Debug for SourceFile {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("SourceFile")
            .field("len", &self.len)
            .finish()
    }
}

/// 地址的协议部分，小写；不是地址时为空。
pub fn scheme(url: &str) -> Option<String> {
    let colon = url.find(':')?;
    let scheme = &url[..colon];
    let mut chars = scheme.chars();
    let first = chars.next()?;
    (first.is_ascii_alphabetic()
        && chars.all(|c| c.is_ascii_alphanumeric() || matches!(c, '+' | '-' | '.')))
    .then(|| scheme.to_ascii_lowercase())
}

/// 用户认得的名字：本地路径或网址的最后一段。网址以 `/` 结尾等没有名字时为空。
pub fn name(url: &str) -> Option<String> {
    match scheme(url)?.as_str() {
        "file" => file_path(url)?
            .file_name()
            .map(|name| name.to_string_lossy().into_owned()),
        "http" | "https" => {
            let path = url.split(['?', '#']).next().unwrap_or(url);
            let after_host = path.splitn(4, '/').nth(3)?;
            let last = after_host.rsplit('/').next()?;
            let name = String::from_utf8(percent_decode(last)).ok()?;
            (!name.is_empty()).then_some(name)
        }
        _ => None,
    }
}

/// 打开 `url` 来读，见 [`MediaSource::open`]。
pub fn open(url: &str) -> Result<SourceFile, CommandError> {
    let scheme = scheme(url)
        .ok_or_else(|| CommandError::new("invalid_url", format!("`{url}` is not a URL")))?;
    if scheme != "file" {
        return Err(CommandError::new(
            "unreadable_source",
            format!("`{url}` cannot be read here: only local files can"),
        ));
    }
    let path = file_path(url).ok_or_else(|| {
        CommandError::new("invalid_url", format!("`{url}` is not a local file URL"))
    })?;
    let unavailable = |error: io::Error| {
        CommandError::new("source_unavailable", format!("{}: {error}", path.display()))
    };
    let file = std::fs::File::open(&path).map_err(unavailable)?;
    let metadata = file.metadata().map_err(unavailable)?;
    if metadata.is_dir() {
        return Err(CommandError::new(
            "source_unavailable",
            format!("{} is a folder", path.display()),
        ));
    }
    Ok(SourceFile::new(file, metadata.len()))
}

/// 本地路径的 `file://` 地址：字母、数字和 `/-_.~` 以外的字节都百分号编码。
pub fn file_url(path: &Path) -> String {
    let text = path.to_string_lossy();
    let mut url = String::from("file://");
    let windows_path;
    let mut drive = false;
    let path: &str = if cfg!(windows) {
        let plain = text
            .strip_prefix(r"\\?\UNC\")
            .map(|rest| format!(r"\\{rest}"))
            .or_else(|| text.strip_prefix(r"\\?\").map(str::to_string))
            .unwrap_or_else(|| text.to_string());
        windows_path = plain.replace('\\', "/");
        match windows_path.strip_prefix("//") {
            // 共享：`file://server/share/…`。
            Some(share) => share,
            None => {
                // `C:/dir` 前面补上根的斜杠；`/dir` 本来就有。
                if !windows_path.starts_with('/') {
                    url.push('/');
                }
                drive = windows_path.as_bytes().get(1) == Some(&b':');
                &windows_path
            }
        }
    } else {
        &text
    };
    for (index, byte) in path.bytes().enumerate() {
        match byte {
            b'A'..=b'Z' | b'a'..=b'z' | b'0'..=b'9' | b'/' | b'-' | b'_' | b'.' | b'~' => {
                url.push(byte as char)
            }
            b':' if drive && index == 1 => url.push(':'),
            _ => url.push_str(&format!("%{byte:02X}")),
        }
    }
    url
}

/// `file:` 地址指的本地路径，已解开百分号编码；不是本地文件地址时为空。
pub fn file_path(url: &str) -> Option<PathBuf> {
    file_path_text(url, cfg!(windows)).map(PathBuf::from)
}

fn file_path_text(url: &str, windows: bool) -> Option<String> {
    if scheme(url)? != "file" {
        return None;
    }
    let rest = &url[5..];
    let rest = rest.split(['?', '#']).next().unwrap_or(rest);
    let (host, path) = match rest.strip_prefix("//") {
        Some(authority) => match authority.find('/') {
            Some(slash) => (&authority[..slash], &authority[slash..]),
            None => (authority, ""),
        },
        None => ("", rest),
    };
    if !path.starts_with('/') {
        return None;
    }
    let path = String::from_utf8(percent_decode(path)).ok()?;
    let local = host.is_empty() || host.eq_ignore_ascii_case("localhost");
    if !windows {
        return local.then_some(path);
    }
    let path = path.replace('/', "\\");
    if !local {
        return Some(format!(r"\\{host}{path}"));
    }
    // `\C:\dir` 去掉盘符前的斜杠。
    let bytes = path.as_bytes();
    if bytes.len() >= 3 && bytes[1].is_ascii_alphabetic() && bytes[2] == b':' {
        Some(path[1..].to_string())
    } else {
        Some(path)
    }
}

fn percent_decode(text: &str) -> Vec<u8> {
    let bytes = text.as_bytes();
    let mut decoded = Vec::with_capacity(bytes.len());
    let mut i = 0;
    while i < bytes.len() {
        let hex = bytes
            .get(i + 1..i + 3)
            .and_then(|hex| u8::from_str_radix(std::str::from_utf8(hex).ok()?, 16).ok());
        match (bytes[i], hex) {
            (b'%', Some(byte)) => {
                decoded.push(byte);
                i += 3;
            }
            (byte, _) => {
                decoded.push(byte);
                i += 1;
            }
        }
    }
    decoded
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_windows_path_round_trips_through_its_url() {
        assert_eq!(
            file_path_text("file:///C:/dir/a%20b.mkv", true).as_deref(),
            Some(r"C:\dir\a b.mkv")
        );
        assert_eq!(
            file_path_text("file://server/share/x", true).as_deref(),
            Some(r"\\server\share\x")
        );
        assert_eq!(
            file_path_text("file:///home/a%E7%95%AA.mkv", false).as_deref(),
            Some("/home/a番.mkv")
        );
    }

    #[test]
    fn the_name_is_the_last_part() {
        assert_eq!(
            name("https://example.com/v/%E7%95%AA.mkv?x=1").as_deref(),
            Some("番.mkv")
        );
        assert_eq!(name("https://example.com/"), None);
        assert_eq!(name("not a url"), None);
    }

    #[test]
    fn a_web_address_cannot_be_opened() {
        let error = open("https://example.com/a.mkv").unwrap_err();
        assert_eq!(error.code, "unreadable_source");
    }
}
