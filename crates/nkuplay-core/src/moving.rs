//! 数据文件夹换地方：Windows 版的数据文件夹从 `com.example.nkuplay` 改名成
//! `io.github.subarudesu7.nkuplay`。搬家由 [`move_data`] 在引擎启动前做；存下的绝对路径
//! （背景图副本、继续观看的画面）还指着旧地方，引擎启动时到现在的文件夹里找同名的改过来。

use crate::library::Library;
use crate::settings::Settings;
use std::path::{Path, PathBuf};

/// 把数据文件夹从 `old` 搬到 `new`，返回这次该用哪个：`new` 已经在就用它，`old` 不动、不合并；
/// 只有 `old` 在就整个改名过去（同一个盘，一步到位）；搬不动（比如另一个 Nkuplay 开着、
/// 文件被占）这次接着用 `old`，下次启动再试；都不在用 `new`。
pub fn move_data(old: &Path, new: &Path) -> PathBuf {
    if new.exists() || !old.is_dir() {
        return new.to_path_buf();
    }
    match std::fs::rename(old, new) {
        Ok(()) => new.to_path_buf(),
        Err(error) => {
            eprintln!(
                "nkuplay: {} is not moved to {}: {error}",
                old.display(),
                new.display()
            );
            old.to_path_buf()
        }
    }
}

/// 存下的文件 `path` 不在原处了时，到 `folder` 里找同名的；找到返回新路径。
fn rehome(path: &Path, folder: &Path) -> Option<PathBuf> {
    if path.as_os_str().is_empty() || path.is_file() {
        return None;
    }
    let moved = folder.join(path.file_name()?);
    (moved != path && moved.is_file()).then_some(moved)
}

/// 背景图副本不在原处时改成 `folder`（数据文件夹的 `backgrounds`）里同名的；改了返回 `true`。
pub(crate) fn rehome_background(settings: &mut Settings, folder: &Path) -> bool {
    match rehome(Path::new(&settings.background), folder) {
        Some(moved) => {
            settings.background = moved.to_string_lossy().into_owned();
            true
        }
        None => false,
    }
}

/// 继续观看的画面不在原处时改成 `folder`（缓存的 `shots`）里同名的；改了返回 `true`。
pub(crate) fn rehome_shots(library: &mut Library, folder: &Path) -> bool {
    let mut moved = false;
    for recent in &mut library.recents {
        if let Some(found) = recent.shot.as_deref().and_then(|shot| rehome(shot, folder)) {
            recent.shot = Some(found);
            moved = true;
        }
    }
    moved
}

#[cfg(test)]
mod tests {
    use super::*;

    /// 测试用的空文件夹，用完删掉。
    struct Scratch(PathBuf);

    impl Scratch {
        fn named(name: &str) -> Self {
            let path =
                std::env::temp_dir().join(format!("nkuplay-moving-{}-{name}", std::process::id()));
            let _ = std::fs::remove_dir_all(&path);
            std::fs::create_dir_all(&path).unwrap();
            Self(path)
        }
    }

    impl Drop for Scratch {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.0);
        }
    }

    #[test]
    fn the_old_folder_moves_over_whole() {
        let root = Scratch::named("move");
        let (old, new) = (root.0.join("old"), root.0.join("new"));
        std::fs::create_dir_all(old.join("Cache")).unwrap();
        std::fs::write(old.join("library.json"), b"{}").unwrap();
        std::fs::write(old.join("Cache").join("shin.json"), b"[]").unwrap();
        assert_eq!(move_data(&old, &new), new);
        assert!(!old.exists());
        assert_eq!(std::fs::read(new.join("library.json")).unwrap(), b"{}");
        assert!(new.join("Cache").join("shin.json").is_file());
        // 搬过以后再启动：直接用新的。
        assert_eq!(move_data(&old, &new), new);
    }

    #[test]
    fn with_both_folders_the_new_one_is_used_and_the_old_one_is_left_alone() {
        let root = Scratch::named("both");
        let (old, new) = (root.0.join("old"), root.0.join("new"));
        std::fs::create_dir_all(&old).unwrap();
        std::fs::create_dir_all(&new).unwrap();
        std::fs::write(old.join("library.json"), b"old").unwrap();
        assert_eq!(move_data(&old, &new), new);
        assert_eq!(std::fs::read(old.join("library.json")).unwrap(), b"old");
        assert!(!new.join("library.json").exists());
    }

    #[test]
    fn a_fresh_install_uses_the_new_folder() {
        let root = Scratch::named("fresh");
        let (old, new) = (root.0.join("old"), root.0.join("new"));
        assert_eq!(move_data(&old, &new), new);
        assert!(!old.exists());
    }

    #[test]
    fn a_folder_that_cannot_move_is_used_where_it_is() {
        let root = Scratch::named("stuck");
        let old = root.0.join("old");
        std::fs::create_dir_all(&old).unwrap();
        // 新文件夹的上一层不存在，改名失败。
        let new = root.0.join("missing").join("new");
        assert_eq!(move_data(&old, &new), old);
        assert!(old.is_dir());
    }

    #[cfg(windows)]
    #[test]
    fn a_folder_with_an_open_file_stays_and_moves_next_time() {
        use std::os::windows::fs::OpenOptionsExt;
        let root = Scratch::named("busy");
        let (old, new) = (root.0.join("old"), root.0.join("new"));
        std::fs::create_dir_all(&old).unwrap();
        // 像另一个 Nkuplay 开着一样占住里面的文件（不许别人删、改名）。
        let busy = std::fs::OpenOptions::new()
            .create(true)
            .truncate(true)
            .write(true)
            .share_mode(0)
            .open(old.join("library.json"))
            .unwrap();
        assert_eq!(move_data(&old, &new), old);
        assert!(!new.exists());
        drop(busy);
        assert_eq!(move_data(&old, &new), new);
    }

    #[test]
    fn stored_paths_follow_the_moved_files() {
        let root = Scratch::named("paths");
        let (old, new) = (root.0.join("old"), root.0.join("new"));
        let backgrounds = new.join("backgrounds");
        let shots = new.join("Cache").join("shots");
        std::fs::create_dir_all(&backgrounds).unwrap();
        std::fs::create_dir_all(&shots).unwrap();
        std::fs::write(backgrounds.join("1.jpg"), b"jpg").unwrap();
        std::fs::write(shots.join("a.jpg"), b"jpg").unwrap();

        let mut settings = Settings {
            background: old
                .join("backgrounds")
                .join("1.jpg")
                .to_string_lossy()
                .into_owned(),
            ..Settings::default()
        };
        assert!(rehome_background(&mut settings, &backgrounds));
        assert_eq!(Path::new(&settings.background), backgrounds.join("1.jpg"));
        // 已经对了的、没选的不动。
        assert!(!rehome_background(&mut settings, &backgrounds));
        assert!(!rehome_background(&mut Settings::default(), &backgrounds));

        let mut library = Library::default();
        library.opened("file:///a.mkv", "a.mkv");
        library.opened("file:///b.mkv", "b.mkv");
        library.opened("file:///c.mkv", "c.mkv");
        library.recents[0].shot = Some(old.join("Cache").join("shots").join("a.jpg"));
        // 新地方也没有的留着原样（照旧当没有画面）。
        library.recents[1].shot = Some(old.join("Cache").join("shots").join("gone.jpg"));
        assert!(rehome_shots(&mut library, &shots));
        assert_eq!(library.recents[0].shot, Some(shots.join("a.jpg")));
        assert_eq!(
            library.recents[1].shot,
            Some(old.join("Cache").join("shots").join("gone.jpg"))
        );
        assert_eq!(library.recents[2].shot, None);
        assert!(!rehome_shots(&mut library, &shots));
    }
}
