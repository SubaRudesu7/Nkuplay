//! Bangumi 账号：登录（OAuth 或令牌）、记下令牌、和 Bangumi 同步观看记录。
//!
//! 同步是双向的，按集取并集，看过的为准、不会自动取消：
//! - 本机看完一集（播到结尾或标记为看完），几秒后在 Bangumi 上把那一集标成看过；
//!   条目还没收藏（或只是“想看”）时先改成“在看”，正片全部看过了改成“看过”。连不上时记着，下次再发。
//!   只改“在看”和“看过”：搁置、抛弃的条目只标集，不动收藏。
//! - OAuth 的令牌一周左右过期：同步时离过期不到一天就续，服务器说令牌不行了也先续一次再说。
//! - 登录时、启动后和每 30 分钟，读 Bangumi 上的收藏：“在看”的列进观看记录；
//!   媒体库里认出的番在 Bangumi 上看过的集，本机没看完的记成看完。
//!
//! 弹弹play 的作品对 Bangumi 条目，靠详情里的 `Bangumi.tv` 资料站链接；集按条目里的第几话对。
//! 令牌存在系统的凭据管理器里，别的（昵称、观看记录、还没发出去的）存在数据文件夹的 `account.json`。

use crate::{Arrival, NkuplayEngine, details, home, library::Library, player, unix_now};
use chrono::{DateTime, FixedOffset, Local, TimeZone};
use nkuplay_bangumi::{
    App, Client, Collection, CollectionType, Episode, EpisodeCollection, Error, Token, User,
};
use nkuplay_protocol::{AccountPhase, CommandError, Effect, MediaSource, WatchingShow};
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet};
use std::io::{Read, Write};
use std::net::{TcpListener, TcpStream};
use std::path::PathBuf;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::{Duration, Instant};

/// Windows 上 OAuth 回调的端口：在 bgm.tv/dev/app 注册应用时，回调地址填 [`redirect`] 给出的这个。
pub(crate) const REDIRECT_PORT: u16 = 61423;
/// 安卓上 OAuth 的回调地址：浏览器转到它时，系统按清单里登记的把它交回应用。
/// 安卓在 bgm.tv/dev/app 另注册了一个应用，回调地址填的是这个（凭证见 `App::built_in`）。
const CALLBACK_LINK: &str = "nkuplay://callback";
/// 授权完是不是由系统把回调地址交回应用、界面再发 `FinishSignIn`（安卓），
/// 而不是在本机端口上自己接（Windows）。
const BY_LINK: bool = cfg!(target_os = "android");
/// next.bgm.tv 上生成令牌的那一页。
const TOKEN_PAGE: &str = "https://next.bgm.tv/demo/access-token";
/// 多久自动同步一次；看完一集以后多久发出去（几集连着看完时一起发）。
const SYNC_EVERY: Duration = Duration::from_secs(30 * 60);
const PUSH_AFTER: Duration = Duration::from_secs(3);
/// 启动以后等一会儿再同步，不和打开首页抢网络。
const SYNC_AFTER_START: Duration = Duration::from_secs(5);
/// 浏览器授权最多等多久。
const AUTHORIZE_WAIT: Duration = Duration::from_secs(5 * 60);
const FILE: &str = "account.json";

pub(crate) fn redirect() -> String {
    if BY_LINK {
        CALLBACK_LINK.to_string()
    } else {
        format!("http://127.0.0.1:{REDIRECT_PORT}/callback")
    }
}

/// 令牌存在哪里。
pub(crate) trait Vault: Send + Sync {
    fn load(&self) -> Option<Token>;
    fn save(&self, token: &Token);
    fn clear(&self);
}

/// 平台自己存令牌的地方（安卓用 Keystore 加密后存）。存取的是一段文字，引擎自己转成令牌。
pub trait TokenStore: Send + Sync {
    /// 存着的那段文字；没有时为空。
    fn load(&self) -> Option<String>;
    fn save(&self, text: String);
    fn clear(&self);
}

/// 把平台的 [`TokenStore`] 当作 [`Vault`] 用：令牌存成 JSON。
pub(crate) struct Stored(pub(crate) Arc<dyn TokenStore>);

impl Vault for Stored {
    fn load(&self) -> Option<Token> {
        serde_json::from_str(&self.0.load()?).ok()
    }

    fn save(&self, token: &Token) {
        if let Ok(text) = serde_json::to_string(token) {
            self.0.save(text);
        }
    }

    fn clear(&self) {
        self.0.clear();
    }
}

/// Windows 的凭据管理器。
#[cfg(windows)]
pub(crate) struct Keyring;

#[cfg(windows)]
impl Keyring {
    fn entry() -> Option<keyring::Entry> {
        keyring::Entry::new("Nkuplay", "bangumi").ok()
    }
}

#[cfg(windows)]
impl Vault for Keyring {
    fn load(&self) -> Option<Token> {
        serde_json::from_str(&Self::entry()?.get_password().ok()?).ok()
    }

    fn save(&self, token: &Token) {
        if let (Some(entry), Ok(text)) = (Self::entry(), serde_json::to_string(token)) {
            let _ = entry.set_password(&text);
        }
    }

    fn clear(&self) {
        if let Some(entry) = Self::entry() {
            let _ = entry.delete_credential();
        }
    }
}

/// Bangumi 那边的事。测试里换成假的。
pub(crate) trait Remote: Send + Sync {
    /// 授权页的地址；这个构建没有应用凭证时为空。
    fn authorize_url(&self, state: &str) -> Option<String>;
    fn exchange(&self, code: &str) -> Result<Token, Error>;
    fn refresh(&self, token: &Token) -> Result<Token, Error>;
    fn me(&self, token: &Token) -> Result<User, Error>;
    fn collections(&self, token: &Token, username: &str) -> Result<Vec<Collection>, Error>;
    fn collection(&self, token: &Token, subject: i64) -> Result<Option<Collection>, Error>;
    fn set_collection(
        &self,
        token: &Token,
        subject: i64,
        kind: CollectionType,
    ) -> Result<(), Error>;
    fn episodes(&self, token: &Token, subject: i64) -> Result<Vec<Episode>, Error>;
    fn episode_collections(
        &self,
        token: &Token,
        subject: i64,
    ) -> Result<Vec<EpisodeCollection>, Error>;
    fn mark_watched(&self, token: &Token, subject: i64, episodes: &[i64]) -> Result<(), Error>;
}

/// 真的 Bangumi。
pub(crate) struct Live {
    app: Option<App>,
}

impl Live {
    pub(crate) fn built_in() -> Self {
        Self {
            app: App::built_in(),
        }
    }
}

impl Remote for Live {
    fn authorize_url(&self, state: &str) -> Option<String> {
        Some(self.app.as_ref()?.authorize_url(&redirect(), state))
    }

    fn exchange(&self, code: &str) -> Result<Token, Error> {
        self.app
            .as_ref()
            .ok_or(Error::MissingCredentials)?
            .exchange(code, &redirect())
    }

    fn refresh(&self, token: &Token) -> Result<Token, Error> {
        self.app
            .as_ref()
            .ok_or(Error::MissingCredentials)?
            .refresh(token, &redirect())
    }

    fn me(&self, token: &Token) -> Result<User, Error> {
        Client::new(&token.access).me()
    }

    fn collections(&self, token: &Token, username: &str) -> Result<Vec<Collection>, Error> {
        Client::new(&token.access).collections(username, None)
    }

    fn collection(&self, token: &Token, subject: i64) -> Result<Option<Collection>, Error> {
        Client::new(&token.access).collection(subject)
    }

    fn set_collection(
        &self,
        token: &Token,
        subject: i64,
        kind: CollectionType,
    ) -> Result<(), Error> {
        Client::new(&token.access).set_collection(subject, kind)
    }

    fn episodes(&self, token: &Token, subject: i64) -> Result<Vec<Episode>, Error> {
        Client::new(&token.access).episodes(subject)
    }

    fn episode_collections(
        &self,
        token: &Token,
        subject: i64,
    ) -> Result<Vec<EpisodeCollection>, Error> {
        Client::new(&token.access).episode_collections(subject)
    }

    fn mark_watched(&self, token: &Token, subject: i64, episodes: &[i64]) -> Result<(), Error> {
        Client::new(&token.access).mark_watched(subject, episodes)
    }
}

/// 弹弹play 的作品 `anime_id` 的第 `number` 话看完了，还没告诉 Bangumi。
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
pub(crate) struct Pending {
    pub anime_id: i64,
    pub number: u32,
}

/// 观看记录里的一部（Bangumi 上在看的）。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub(crate) struct Watching {
    pub subject_id: i64,
    pub title: String,
    pub poster: String,
    /// 最后改动的时候（Unix 秒）。
    pub updated_at: i64,
    pub watched: i64,
    pub total: i64,
}

/// 存进 `account.json` 的。
#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub(crate) struct Saved {
    pub user: Option<User>,
    pub synced_at: Option<u64>,
    pub watching: Vec<Watching>,
    pub pending: Vec<Pending>,
    /// 弹弹play 的作品编号到 Bangumi 条目编号；查过对不上的是 0。
    pub subjects: BTreeMap<i64, i64>,
}

/// 引擎里账号的全部。
pub(crate) struct Account {
    pub(crate) remote: Arc<dyn Remote>,
    vault: Option<Arc<dyn Vault>>,
    folder: Option<PathBuf>,
    token: Option<Token>,
    saved: Saved,
    phase: AccountPhase,
    problem: String,
    syncing: bool,
    /// 等着浏览器授权的那个后台任务的“别等了”。
    waiting: Option<Arc<AtomicBool>>,
    /// 授权完由系统把回调地址交回来（见 [`BY_LINK`]）；测试里改。
    by_link: bool,
    /// 交回来时要对上的 `state`；不在等时为空。
    expected: Option<String>,
    /// 每登录、退出一次加一：还在路上的结果属于以前的登录就丢掉。
    generation: u64,
    pub(crate) next_sync: Option<Instant>,
}

impl Account {
    /// 读 `folder` 里存下的；令牌在 `vault` 里（没有时不存令牌）。
    pub(crate) fn new(
        remote: Arc<dyn Remote>,
        vault: Option<Arc<dyn Vault>>,
        folder: Option<PathBuf>,
    ) -> Self {
        let mut account = Self {
            remote,
            vault: None,
            folder,
            token: None,
            saved: Saved::default(),
            phase: AccountPhase::SignedOut,
            problem: String::new(),
            syncing: false,
            waiting: None,
            by_link: BY_LINK,
            expected: None,
            generation: 0,
            next_sync: None,
        };
        account.use_vault(vault);
        account
    }

    /// 换存令牌的地方，读出里面的令牌：有令牌又有存下的用户就算登录着，过一会儿同步。
    pub(crate) fn use_vault(&mut self, vault: Option<Arc<dyn Vault>>) {
        self.vault = vault;
        self.token = self.vault.as_ref().and_then(|vault| vault.load());
        self.saved = self
            .folder
            .as_ref()
            .and_then(|folder| std::fs::read(folder.join(FILE)).ok())
            .and_then(|bytes| serde_json::from_slice(&bytes).ok())
            .unwrap_or_default();
        if self.token.is_some() && self.saved.user.is_some() {
            self.phase = AccountPhase::SignedIn;
            self.next_sync = Some(Instant::now() + SYNC_AFTER_START);
        } else {
            self.phase = AccountPhase::SignedOut;
            self.token = None;
        }
    }

    fn save(&self) {
        let Some(folder) = &self.folder else {
            return;
        };
        let _ = std::fs::create_dir_all(folder);
        if let Ok(bytes) = serde_json::to_vec_pretty(&self.saved) {
            let _ = std::fs::write(folder.join(FILE), bytes);
        }
    }

    fn signed_in(&self) -> bool {
        self.phase == AccountPhase::SignedIn
    }

    /// 别再等浏览器授权了。
    fn stop_waiting(&mut self) {
        if let Some(stop) = self.waiting.take() {
            stop.store(true, Ordering::SeqCst);
        }
        self.expected = None;
    }
}

/// 登录的结果：令牌和它是谁的。
pub(crate) type SignedIn = Result<(Token, User), String>;

/// 一次同步交回来的。
#[derive(Debug)]
pub(crate) struct Synced {
    /// 续过期的新令牌。
    token: Option<Token>,
    collections: Vec<Collection>,
    /// 发出去了的（或者对不上 Bangumi、不用再发的）。
    sent: Vec<Pending>,
    /// 新查到的作品到条目。
    subjects: BTreeMap<i64, i64>,
    /// 媒体库里的作品在 Bangumi 上看过了哪几话；`None` 是整部看完了。
    watched: Vec<(i64, Option<Vec<u32>>)>,
}

/// 同步失败：给用户看的一句话，和是不是令牌不行了（要重新登录）。
pub(crate) type SyncFailed = (String, bool);

impl NkuplayEngine {
    /// 把账号写进界面的状态。
    pub(crate) fn publish_account(&mut self) {
        let now = self.now_here();
        let account = &self.account;
        let state = &mut self.state;
        state.account_phase = account.phase;
        state.account_oauth = account.remote.authorize_url("").is_some();
        state.account_problem = account.problem.clone();
        state.account_syncing = account.syncing;
        let user = account.saved.user.as_ref().filter(|_| account.signed_in());
        state.account_name = user.map_or_else(String::new, |user| {
            if user.nickname.is_empty() {
                user.username.clone()
            } else {
                user.nickname.clone()
            }
        });
        let avatar = user.map_or("", |user| user.avatar.medium_or_any());
        state.account_has_avatar = !avatar.is_empty();
        state.account_avatar = MediaSource::new(avatar);
        state.account_synced = account
            .saved
            .synced_at
            .filter(|_| user.is_some())
            .and_then(|at| local(at as i64))
            .map(|at| home::when_text(at, now))
            .unwrap_or_default();
        state.account_watching = if user.is_some() {
            account
                .saved
                .watching
                .iter()
                .map(|show| WatchingShow {
                    id: show.subject_id,
                    title: show.title.clone(),
                    poster: MediaSource::new(&show.poster),
                    has_poster: !show.poster.is_empty(),
                    when: local(show.updated_at)
                        .map(|at| home::when_text(at, now))
                        .unwrap_or_default(),
                    watched: show.watched,
                    total: show.total,
                    bar: if show.total > 0 {
                        (show.watched as f64 / show.total as f64).clamp(0.0, 1.0)
                    } else {
                        0.0
                    },
                })
                .collect()
        } else {
            Vec::new()
        };
    }

    /// 本地的现在（测试里是固定的那一刻）。
    fn now_here(&self) -> DateTime<FixedOffset> {
        (self.today.clock)().with_timezone(&Local).fixed_offset()
    }

    pub(crate) fn sign_in_at(&mut self) -> Result<(), CommandError> {
        if matches!(
            self.account.phase,
            AccountPhase::Authorizing | AccountPhase::Checking
        ) {
            return Ok(());
        }
        let state = random_state();
        let Some(url) = self.account.remote.authorize_url(&state) else {
            return Err(CommandError::new(
                "no_bangumi_app",
                "this build has no Bangumi client_id and client_secret",
            ));
        };
        // 在本机端口上接的，先在这里占住端口，浏览器转回来时一定有人接。
        let listener = if self.account.by_link {
            None
        } else {
            match TcpListener::bind(("127.0.0.1", REDIRECT_PORT)) {
                Ok(listener) => Some(listener),
                Err(_) => {
                    self.account.problem = format!("端口 {REDIRECT_PORT} 被占用");
                    self.publish_account();
                    return Ok(());
                }
            }
        };
        self.account.stop_waiting();
        self.account.generation += 1;
        self.account.phase = AccountPhase::Authorizing;
        self.account.problem.clear();
        self.effects.push(Effect::OpenUrl { url });
        match listener {
            // 系统把回调地址交回应用后，界面发 FinishSignIn。
            None => self.account.expected = Some(state),
            Some(listener) => {
                let stop = Arc::new(AtomicBool::new(false));
                self.account.waiting = Some(stop.clone());
                let generation = self.account.generation;
                let remote = self.account.remote.clone();
                self.in_background(move || {
                    let result = wait_for_code(listener, &state, &stop)
                        .and_then(|code| signed_in_with(remote.as_ref(), &code));
                    Arrival::SignedIn(generation, result)
                });
            }
        }
        self.publish_account();
        Ok(())
    }

    pub(crate) fn finish_sign_in_at(&mut self, url: &str) -> Result<(), CommandError> {
        // 不在等授权（例如取消了以后才转回来）时不理。
        let Some(state) = self.account.expected.clone() else {
            return Ok(());
        };
        let query = url.split_once('?').map_or("", |(_, query)| query);
        let query = query.split('#').next().unwrap_or("");
        // `state` 对不上：别的网页冒充的回调，接着等。
        let Some(result) = callback_result(query, &state) else {
            return Ok(());
        };
        self.account.expected = None;
        let generation = self.account.generation;
        match result {
            Ok(code) => {
                let remote = self.account.remote.clone();
                self.in_background(move || {
                    Arrival::SignedIn(generation, signed_in_with(remote.as_ref(), &code))
                });
            }
            Err(reason) => self.take_signed_in(generation, Err(reason)),
        }
        Ok(())
    }

    pub(crate) fn cancel_sign_in_at(&mut self) -> Result<(), CommandError> {
        if self.account.phase == AccountPhase::Authorizing
            || self.account.phase == AccountPhase::Checking
        {
            self.account.stop_waiting();
            self.account.generation += 1;
            self.account.phase = AccountPhase::SignedOut;
            self.account.problem.clear();
            self.publish_account();
        }
        Ok(())
    }

    pub(crate) fn sign_in_with_token_at(&mut self, token: String) -> Result<(), CommandError> {
        let token = Token::personal(token);
        if token.access.is_empty() {
            return Err(CommandError::new("empty_token", "the token is empty"));
        }
        self.account.stop_waiting();
        self.account.generation += 1;
        self.account.phase = AccountPhase::Checking;
        self.account.problem.clear();
        let generation = self.account.generation;
        let remote = self.account.remote.clone();
        self.in_background(move || {
            let result = match remote.me(&token) {
                Ok(user) => Ok((token, user)),
                Err(Error::Unauthorized) => Err("令牌无效".to_string()),
                Err(error) => Err(words(&error)),
            };
            Arrival::SignedIn(generation, result)
        });
        self.publish_account();
        Ok(())
    }

    pub(crate) fn open_token_page_at(&mut self) -> Result<(), CommandError> {
        self.effects.push(Effect::OpenUrl {
            url: TOKEN_PAGE.to_string(),
        });
        Ok(())
    }

    pub(crate) fn sign_out_at(&mut self) -> Result<(), CommandError> {
        self.account.stop_waiting();
        self.account.generation += 1;
        if let Some(vault) = &self.account.vault {
            vault.clear();
        }
        self.account.token = None;
        // 作品到条目的对应留着，下次登录不用再查。
        let subjects = std::mem::take(&mut self.account.saved.subjects);
        self.account.saved = Saved {
            subjects,
            ..Saved::default()
        };
        self.account.save();
        self.account.phase = AccountPhase::SignedOut;
        self.account.problem.clear();
        self.account.syncing = false;
        self.account.next_sync = None;
        self.publish_account();
        Ok(())
    }

    pub(crate) fn sync_account_at(&mut self) -> Result<(), CommandError> {
        self.start_sync();
        Ok(())
    }

    /// 登录的结果到了。
    pub(crate) fn take_signed_in(&mut self, generation: u64, result: SignedIn) {
        if generation != self.account.generation {
            return;
        }
        self.account.waiting = None;
        match result {
            Ok((token, user)) => {
                if let Some(vault) = &self.account.vault {
                    vault.save(&token);
                }
                // 换了个账号：上一个账号同步下来的不算数。
                let same = self
                    .account
                    .saved
                    .user
                    .as_ref()
                    .is_some_and(|old| old.id == user.id);
                if !same {
                    self.account.saved.watching.clear();
                    self.account.saved.synced_at = None;
                }
                self.account.saved.user = Some(user);
                self.account.token = Some(token);
                self.account.phase = AccountPhase::SignedIn;
                self.account.problem.clear();
                self.account.save();
                self.start_sync();
            }
            Err(reason) => {
                self.account.phase = AccountPhase::SignedOut;
                self.account.problem = reason;
            }
        }
        self.publish_account();
    }

    /// 视频 `urls` 刚看完：记下来，过几秒发给 Bangumi。
    pub(crate) fn account_finished(&mut self, urls: &[String]) {
        let mut added = false;
        for url in urls {
            if let Some(pending) = episode_of(&self.library, url)
                && !self.account.saved.pending.contains(&pending)
            {
                self.account.saved.pending.push(pending);
                added = true;
            }
        }
        if !added {
            return;
        }
        self.account.save();
        if self.account.signed_in() {
            let soon = Instant::now() + PUSH_AFTER;
            self.account.next_sync = Some(self.account.next_sync.map_or(soon, |at| at.min(soon)));
        }
    }

    /// 定时同步到时候了。
    pub(crate) fn account_timer(&mut self, now: Instant) {
        if self.account.next_sync.is_some_and(|at| at <= now) {
            self.account.next_sync = None;
            self.start_sync();
        }
    }

    /// 在后台和 Bangumi 同步一次；正在同步时等这次完了再说。
    fn start_sync(&mut self) {
        let (Some(token), Some(user)) =
            (self.account.token.clone(), self.account.saved.user.clone())
        else {
            return;
        };
        if !self.account.signed_in() {
            return;
        }
        if self.account.syncing {
            self.account.next_sync = Some(Instant::now() + PUSH_AFTER);
            return;
        }
        self.account.syncing = true;
        self.account.problem.clear();
        let generation = self.account.generation;
        let remote = self.account.remote.clone();
        let details = self.details_source.clone();
        let pending = self.account.saved.pending.clone();
        let subjects = self.account.saved.subjects.clone();
        // 媒体库里认出了的番，同步时看 Bangumi 上看过了哪几集。
        let library: BTreeSet<i64> = self
            .library
            .folders
            .iter()
            .flat_map(|folder| &folder.series)
            .filter_map(|series| Some(series.identity.as_ref()?.anime_id))
            .collect();
        self.in_background(move || {
            let job = SyncJob {
                remote: remote.as_ref(),
                details: &details,
                token,
                username: user.username,
                subjects,
                found: BTreeMap::new(),
            };
            Arrival::Synced(generation, job.run(&pending, &library))
        });
        self.publish_account();
    }

    /// 同步的结果到了。
    pub(crate) fn take_synced(&mut self, generation: u64, result: Result<Synced, SyncFailed>) {
        if generation != self.account.generation {
            return;
        }
        self.account.syncing = false;
        self.account.next_sync = Some(Instant::now() + SYNC_EVERY);
        match result {
            Ok(synced) => {
                if let Some(token) = synced.token {
                    if let Some(vault) = &self.account.vault {
                        vault.save(&token);
                    }
                    self.account.token = Some(token);
                }
                let saved = &mut self.account.saved;
                saved
                    .pending
                    .retain(|pending| !synced.sent.contains(pending));
                saved.subjects.extend(synced.subjects);
                saved.watching = watching_of(&synced.collections);
                saved.synced_at = Some(unix_now());
                // 发的时候又看完了的还要发。
                if !saved.pending.is_empty() {
                    self.account.next_sync = Some(Instant::now() + PUSH_AFTER);
                }
                self.account.save();
                self.mark_from_bangumi(&synced.watched);
            }
            Err((reason, expired)) => {
                if expired {
                    // 令牌不能用了：退出登录，要用户重新登录。
                    let _ = self.sign_out_at();
                }
                self.account.problem = reason;
            }
        }
        self.publish_account();
    }

    /// Bangumi 上看过的集，本机没看完的记成看完（正在播的那一集不动）。
    fn mark_from_bangumi(&mut self, watched: &[(i64, Option<Vec<u32>>)]) {
        let playing = self.playing.as_ref().map(|(url, _)| url.clone());
        let now = unix_now();
        let mut urls = Vec::new();
        for (anime_id, numbers) in watched {
            for series in self
                .library
                .folders
                .iter()
                .flat_map(|folder| &folder.series)
            {
                if series.identity.as_ref().map(|identity| identity.anime_id) != Some(*anime_id) {
                    continue;
                }
                for episode in &series.episodes {
                    let seen = match (numbers, episode.episode) {
                        (None, _) => true,
                        (Some(numbers), Some(number)) => numbers.contains(&number),
                        (Some(_), None) => false,
                    };
                    let done = self
                        .library
                        .progress
                        .get(&episode.url)
                        .is_some_and(|watched| watched.finished());
                    if seen && !done && playing.as_deref() != Some(episode.url.as_str()) {
                        urls.push(episode.url.clone());
                    }
                }
            }
        }
        if urls.is_empty() {
            return;
        }
        for url in &urls {
            self.library.finish(url, now);
        }
        self.save_library();
        self.publish_detail();
    }
}

/// 后台同步一次要用的。
struct SyncJob<'a> {
    remote: &'a dyn Remote,
    details: &'a details::Source,
    token: Token,
    username: String,
    /// 已经知道的作品到条目，和这次新查到的。
    subjects: BTreeMap<i64, i64>,
    found: BTreeMap<i64, i64>,
}

impl SyncJob<'_> {
    fn run(mut self, pending: &[Pending], library: &BTreeSet<i64>) -> Result<Synced, SyncFailed> {
        // 连不上只是这次失败；令牌被拒、续不了是登录过期了。
        let fail = |error: Error| {
            let expired = !matches!(error, Error::Transport(_));
            let reason = if expired {
                "登录过期了".to_string()
            } else {
                "同步失败".to_string()
            };
            (reason, expired)
        };
        let mut renewed = None;
        if self.token.due(unix_now()) {
            renewed = Some(self.renew().map_err(fail)?);
        }
        let mut result = self.attempt(pending, library);
        // 令牌提前失效了：能续的续一次再试。
        if matches!(result, Err(Error::Unauthorized))
            && renewed.is_none()
            && self.token.refresh.is_some()
        {
            renewed = Some(self.renew().map_err(fail)?);
            result = self.attempt(pending, library);
        }
        let (sent, collections, watched) = result.map_err(|error| match error {
            Error::Transport(_) => fail(error),
            Error::Unauthorized => fail(error),
            // 别的错误（服务器出错、应答读不懂）只是这次没同步成。
            _ => ("同步失败".to_string(), false),
        })?;
        Ok(Synced {
            token: renewed,
            collections,
            sent,
            subjects: self.found,
            watched,
        })
    }

    /// 续令牌，换上新的。
    fn renew(&mut self) -> Result<Token, Error> {
        let token = self.remote.refresh(&self.token)?;
        self.token = token.clone();
        Ok(token)
    }

    /// 发出去、再读回来。
    #[allow(clippy::type_complexity)]
    fn attempt(
        &mut self,
        pending: &[Pending],
        library: &BTreeSet<i64>,
    ) -> Result<(Vec<Pending>, Vec<Collection>, Vec<(i64, Option<Vec<u32>>)>), Error> {
        let sent = self.push(pending)?;
        let collections = self.remote.collections(&self.token, &self.username)?;
        let watched = self.pull(&collections, library);
        Ok((sent, collections, watched))
    }

    /// 作品 `anime_id` 是 Bangumi 的哪个条目：先看记下的，再看弹弹play 详情里的资料站链接。
    fn subject_of(&mut self, anime_id: i64) -> Option<i64> {
        if let Some(&subject) = self.subjects.get(&anime_id) {
            return (subject > 0).then_some(subject);
        }
        let info = self
            .details
            .cached(anime_id)
            .or_else(|| self.details.download(anime_id, unix_now()).ok())?;
        let subject = info
            .details
            .as_ref()
            .and_then(details::bangumi_subject)
            .unwrap_or(0);
        self.subjects.insert(anime_id, subject);
        self.found.insert(anime_id, subject);
        (subject > 0).then_some(subject)
    }

    /// 把看完的集发出去，返回发完了的（对不上的也算，不再发）。连不上时停下，剩下的下次再发；
    /// 令牌不行了是错误。
    fn push(&mut self, pending: &[Pending]) -> Result<Vec<Pending>, Error> {
        let mut sent = Vec::new();
        let mut by_subject: BTreeMap<i64, Vec<Pending>> = BTreeMap::new();
        for item in pending {
            match self.subject_of(item.anime_id) {
                Some(subject) => by_subject.entry(subject).or_default().push(*item),
                None => sent.push(*item),
            }
        }
        for (subject, items) in by_subject {
            match self.push_subject(subject, &items) {
                Ok(()) => sent.extend(items),
                Err(Error::Unauthorized) => return Err(Error::Unauthorized),
                Err(Error::Transport(_)) => break,
                // 服务器不收（例如条目不对）：不再发。
                Err(_) => sent.extend(items),
            }
        }
        Ok(sent)
    }

    fn push_subject(&self, subject: i64, items: &[Pending]) -> Result<(), Error> {
        let episodes = self.remote.episodes(&self.token, subject)?;
        let ids: Vec<i64> = items
            .iter()
            .filter_map(|item| {
                episodes
                    .iter()
                    .find(|episode| episode.kind == 0 && episode.number() == Some(item.number))
                    .map(|episode| episode.id)
            })
            .collect();
        if ids.is_empty() {
            return Ok(());
        }
        // 没收藏或只是想看的，先改成在看；看过、搁置、抛弃的不动。
        let kind = self
            .remote
            .collection(&self.token, subject)?
            .and_then(|collection| collection.collection_type());
        if matches!(kind, None | Some(CollectionType::Wish)) {
            self.remote
                .set_collection(&self.token, subject, CollectionType::Doing)?;
        }
        self.remote.mark_watched(&self.token, subject, &ids)?;
        // 在看的番正片全部看过了（还没播的集也算没看），改成看过。
        if matches!(
            kind,
            None | Some(CollectionType::Wish) | Some(CollectionType::Doing)
        ) {
            let mine = self.remote.episode_collections(&self.token, subject)?;
            if !mine.is_empty() && mine.iter().all(EpisodeCollection::watched) {
                self.remote
                    .set_collection(&self.token, subject, CollectionType::Done)?;
            }
        }
        Ok(())
    }

    /// 媒体库里的番在 Bangumi 上看过了哪几集。单个条目读不到就跳过。
    fn pull(
        &mut self,
        collections: &[Collection],
        library: &BTreeSet<i64>,
    ) -> Vec<(i64, Option<Vec<u32>>)> {
        let mut watched = Vec::new();
        for &anime_id in library {
            let Some(subject) = self.subject_of(anime_id) else {
                continue;
            };
            let Some(collection) = collections.iter().find(|c| c.subject_id == subject) else {
                continue;
            };
            match collection.collection_type() {
                Some(CollectionType::Done) => watched.push((anime_id, None)),
                _ if collection.ep_status > 0 => {
                    if let Ok(episodes) = self.remote.episode_collections(&self.token, subject) {
                        let numbers: Vec<u32> = episodes
                            .iter()
                            .filter(|episode| episode.watched())
                            .filter_map(|episode| episode.episode.number())
                            .collect();
                        if !numbers.is_empty() {
                            watched.push((anime_id, Some(numbers)));
                        }
                    }
                }
                _ => {}
            }
        }
        watched
    }
}

/// Bangumi 上在看的，最近改动的在前。
fn watching_of(collections: &[Collection]) -> Vec<Watching> {
    let mut watching: Vec<Watching> = collections
        .iter()
        .filter(|collection| collection.collection_type() == Some(CollectionType::Doing))
        .filter_map(|collection| {
            let subject = collection.subject.as_ref()?;
            Some(Watching {
                subject_id: collection.subject_id,
                title: subject.title().to_string(),
                poster: subject.images.medium_or_any().to_string(),
                updated_at: DateTime::parse_from_rfc3339(&collection.updated_at)
                    .map_or(0, |at| at.timestamp()),
                watched: collection.ep_status,
                total: subject.eps,
            })
        })
        .collect();
    watching.sort_by_key(|show| std::cmp::Reverse(show.updated_at));
    watching
}

/// 视频 `url` 是哪部作品的第几话：开始播放时弹弹play 认出的剧集名，没有时看媒体库里的文件名。
fn episode_of(library: &Library, url: &str) -> Option<Pending> {
    if let Some(recent) = library.recents.iter().find(|recent| recent.url == url)
        && let Some(anime_id) = library.anime_of(recent)
        && let Some(number) = player::episode_number(&recent.episode)
    {
        return Some(Pending { anime_id, number });
    }
    library
        .folders
        .iter()
        .flat_map(|folder| &folder.series)
        .find_map(|series| {
            let anime_id = series.identity.as_ref()?.anime_id;
            let file = series.episodes.iter().find(|file| file.url == url)?;
            Some(Pending {
                anime_id,
                number: file.episode?,
            })
        })
}

/// Unix 秒换成本地时间。
fn local(at: i64) -> Option<DateTime<FixedOffset>> {
    (at > 0).then(|| {
        Local
            .timestamp_opt(at, 0)
            .single()
            .map(|at| at.fixed_offset())
    })?
}

/// 给用户看的一句话。
fn words(error: &Error) -> String {
    match error {
        Error::Unauthorized => "授权没有通过".to_string(),
        Error::Transport(_) => "连不上 Bangumi".to_string(),
        _ => "登录失败".to_string(),
    }
}

/// OAuth 的 `state`：每次不一样，防止别的网页冒充回调。
fn random_state() -> String {
    use std::hash::{BuildHasher, Hasher};
    let mut hasher = std::collections::hash_map::RandomState::new().build_hasher();
    hasher.write_u128(
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map_or(0, |since| since.as_nanos()),
    );
    format!("{:016x}", hasher.finish())
}

/// 等浏览器转回 `/callback?code=…&state=…`，返回 `code`。用户拒绝、超时或被叫停时是错误。
fn wait_for_code(listener: TcpListener, state: &str, stop: &AtomicBool) -> Result<String, String> {
    listener
        .set_nonblocking(true)
        .map_err(|error| error.to_string())?;
    let deadline = Instant::now() + AUTHORIZE_WAIT;
    while Instant::now() < deadline {
        if stop.load(Ordering::SeqCst) {
            return Err("取消了".to_string());
        }
        match listener.accept() {
            Ok((stream, _)) => {
                if let Some(result) = answer_callback(stream, state) {
                    return result;
                }
            }
            Err(error) if error.kind() == std::io::ErrorKind::WouldBlock => {
                std::thread::sleep(Duration::from_millis(100));
            }
            Err(error) => return Err(error.to_string()),
        }
    }
    Err("授权超时了".to_string())
}

/// 读一个请求并回一页话。是回调时返回结果；别的请求（例如 favicon）返回空，接着等。
fn answer_callback(mut stream: TcpStream, state: &str) -> Option<Result<String, String>> {
    let _ = stream.set_nonblocking(false);
    let _ = stream.set_read_timeout(Some(Duration::from_secs(5)));
    let mut buffer = [0u8; 4096];
    let mut request = Vec::new();
    while !request.windows(4).any(|window| window == b"\r\n\r\n") && request.len() < 16 * 1024 {
        match stream.read(&mut buffer) {
            Ok(0) | Err(_) => break,
            Ok(read) => request.extend_from_slice(&buffer[..read]),
        }
    }
    let request = String::from_utf8_lossy(&request);
    let target = request.split_whitespace().nth(1).unwrap_or("");
    let (path, query) = target.split_once('?').unwrap_or((target, ""));
    let reply = |stream: &mut TcpStream, status: &str, text: &str| {
        let body = format!(
            "<!doctype html><meta charset=\"utf-8\"><title>Nkuplay</title>\
             <body style=\"font:16px system-ui;margin:48px\">{text}</body>"
        );
        let _ = write!(
            stream,
            "HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\n\
             Content-Length: {}\r\nConnection: close\r\n\r\n{body}",
            body.len()
        );
    };
    if path != "/callback" {
        reply(&mut stream, "404 Not Found", "");
        return None;
    }
    let Some(result) = callback_result(query, state) else {
        reply(&mut stream, "400 Bad Request", "");
        return None;
    };
    match &result {
        Ok(_) => reply(&mut stream, "200 OK", "已登录 Nkuplay，可以关掉这一页了。"),
        Err(_) => reply(&mut stream, "200 OK", "没有授权。"),
    }
    Some(result)
}

/// 回调地址的查询串 `query` 里的结果：带着 `code` 是授权了，没有是用户拒绝了。
/// `state` 对不上（不是这次登录的回调）时为空。
fn callback_result(query: &str, state: &str) -> Option<Result<String, String>> {
    let field = |name: &str| {
        query.split('&').find_map(|pair| {
            let (key, value) = pair.split_once('=')?;
            (key == name).then(|| decode(value))
        })
    };
    if field("state").as_deref() != Some(state) {
        return None;
    }
    Some(
        field("code")
            .filter(|code| !code.is_empty())
            .ok_or_else(|| "没有授权".to_string()),
    )
}

/// 拿授权码换令牌，再问令牌是谁的。
fn signed_in_with(remote: &dyn Remote, code: &str) -> SignedIn {
    let token = remote.exchange(code).map_err(|error| words(&error))?;
    let user = remote.me(&token).map_err(|error| words(&error))?;
    Ok((token, user))
}

/// 百分号解码（`+` 当空格）。
fn decode(text: &str) -> String {
    let bytes = text.as_bytes();
    let mut out = Vec::with_capacity(bytes.len());
    let mut at = 0;
    while at < bytes.len() {
        match bytes[at] {
            b'%' if at + 2 < bytes.len() => {
                let hex = std::str::from_utf8(&bytes[at + 1..at + 3]).ok();
                match hex.and_then(|hex| u8::from_str_radix(hex, 16).ok()) {
                    Some(byte) => {
                        out.push(byte);
                        at += 3;
                        continue;
                    }
                    None => out.push(b'%'),
                }
            }
            b'+' => out.push(b' '),
            byte => out.push(byte),
        }
        at += 1;
    }
    String::from_utf8_lossy(&out).into_owned()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::library::{EpisodeFile, FolderEntry, Identity, SeriesEntry};
    use crate::tests::{at_once, no_sources, today};
    use crate::{Sources, library};
    use nkuplay_bangumi::{Images, SlimSubject};
    use nkuplay_dandanplay::OnlineDatabase;
    use nkuplay_protocol::Engine;
    use std::sync::Mutex;

    /// 《再见，拉拉》在 Bangumi 上的条目。
    const LARA: i64 = 495291;

    /// 假的 Bangumi：记下被叫了什么，应答测试给的。
    #[derive(Default)]
    struct Fake {
        calls: Mutex<Vec<String>>,
        collections: Mutex<Vec<Collection>>,
        /// 自己对条目的收藏；没有是没收藏。
        mine: Mutex<Option<Collection>>,
        /// Bangumi 上看过的集；标记了的也加进来。
        watched: Mutex<Vec<u32>>,
        expired: bool,
        /// 令牌是 `old` 时说令牌不行了（要续）。
        stale: bool,
    }

    impl Fake {
        fn log(&self, call: String) {
            self.calls.lock().unwrap().push(call);
        }

        fn calls(&self) -> Vec<String> {
            self.calls.lock().unwrap().clone()
        }
    }

    fn episode(number: u32) -> Episode {
        Episode {
            id: 1000 + i64::from(number),
            kind: 0,
            sort: f64::from(number),
            ep: Some(f64::from(number)),
        }
    }

    fn doing(ep_status: i64) -> Collection {
        Collection {
            subject_id: LARA,
            kind: 3,
            ep_status,
            updated_at: "2026-11-16T20:05:00+08:00".into(),
            subject: Some(SlimSubject {
                id: LARA,
                name: "さよならララ".into(),
                name_cn: "再见，拉拉".into(),
                images: Images {
                    medium: "https://lain.bgm.tv/m.jpg".into(),
                    ..Images::default()
                },
                eps: 12,
            }),
        }
    }

    impl Remote for Fake {
        fn authorize_url(&self, state: &str) -> Option<String> {
            Some(format!("https://bgm.tv/oauth/authorize?state={state}"))
        }

        fn exchange(&self, code: &str) -> Result<Token, Error> {
            Ok(Token::personal(format!("from-{code}")))
        }

        fn refresh(&self, token: &Token) -> Result<Token, Error> {
            self.log(format!("refresh {}", token.access));
            Ok(Token {
                access: "new".into(),
                refresh: Some("r2".into()),
                expires_at: Some(unix_now() + 7 * 24 * 3600),
            })
        }

        fn me(&self, token: &Token) -> Result<User, Error> {
            self.log(format!("me {}", token.access));
            if token.access == "bad" {
                return Err(Error::Unauthorized);
            }
            Ok(User {
                id: 7,
                username: "sai".into(),
                nickname: "Sai".into(),
                avatar: Images {
                    medium: "https://lain.bgm.tv/a.jpg".into(),
                    ..Images::default()
                },
            })
        }

        fn collections(&self, _token: &Token, username: &str) -> Result<Vec<Collection>, Error> {
            self.log(format!("collections {username}"));
            if self.expired || (self.stale && _token.access == "old") {
                return Err(Error::Unauthorized);
            }
            Ok(self.collections.lock().unwrap().clone())
        }

        fn collection(&self, _token: &Token, subject: i64) -> Result<Option<Collection>, Error> {
            self.log(format!("collection {subject}"));
            Ok(self.mine.lock().unwrap().clone())
        }

        fn set_collection(
            &self,
            _token: &Token,
            subject: i64,
            kind: CollectionType,
        ) -> Result<(), Error> {
            self.log(format!("set {subject} {}", kind.code()));
            Ok(())
        }

        fn episodes(&self, _token: &Token, _subject: i64) -> Result<Vec<Episode>, Error> {
            Ok((1..=12).map(episode).collect())
        }

        fn episode_collections(
            &self,
            _token: &Token,
            _subject: i64,
        ) -> Result<Vec<EpisodeCollection>, Error> {
            Ok((1..=12)
                .map(|number| EpisodeCollection {
                    episode: episode(number),
                    kind: if self.watched.lock().unwrap().contains(&number) {
                        2
                    } else {
                        0
                    },
                })
                .collect())
        }

        fn mark_watched(
            &self,
            _token: &Token,
            subject: i64,
            episodes: &[i64],
        ) -> Result<(), Error> {
            self.log(format!("mark {subject} {episodes:?}"));
            self.watched
                .lock()
                .unwrap()
                .extend(episodes.iter().map(|id| (id - 1000) as u32));
            Ok(())
        }
    }

    /// 只记在内存里的令牌。
    #[derive(Default)]
    struct Memory(Mutex<Option<Token>>);

    impl Vault for Memory {
        fn load(&self) -> Option<Token> {
            self.0.lock().unwrap().clone()
        }

        fn save(&self, token: &Token) {
            *self.0.lock().unwrap() = Some(token.clone());
        }

        fn clear(&self) {
            *self.0.lock().unwrap() = None;
        }
    }

    /// 平台存的一段文字（安卓的 Keystore 那样）。
    #[derive(Default)]
    struct Text(Mutex<Option<String>>);

    impl TokenStore for Text {
        fn load(&self) -> Option<String> {
            self.0.lock().unwrap().clone()
        }

        fn save(&self, text: String) {
            *self.0.lock().unwrap() = Some(text);
        }

        fn clear(&self) {
            *self.0.lock().unwrap() = None;
        }
    }

    #[test]
    fn a_platform_store_keeps_the_token_as_text() {
        let text = Arc::new(Text::default());
        let stored = Stored(text.clone());
        assert!(stored.load().is_none());
        stored.save(&Token::personal("abc"));
        assert!(text.load().unwrap().contains("abc"));
        assert_eq!(stored.load().unwrap().access, "abc");
        // 存的不是令牌（例如坏了）时当作没有。
        text.save("not json".into());
        assert!(stored.load().is_none());
        stored.clear();
        assert!(text.load().is_none());
    }

    fn url(number: u32) -> String {
        format!("file:///E:/lara/{number:02}.mkv")
    }

    /// 媒体库里有《再见，拉拉》1 到 3 集、弹弹play 详情里带 Bangumi 链接的引擎，用假的 Bangumi。
    fn engine(fake: Arc<Fake>, vault: Arc<Memory>) -> NkuplayEngine {
        let mut details = details::tests::lara();
        details.online_databases.push(OnlineDatabase {
            name: "Bangumi.tv".into(),
            url: format!("https://bangumi.tv/subject/{LARA}"),
        });
        let api = details::tests::FakeApi {
            details: Some(details),
            ..details::tests::FakeApi::default()
        };
        let mut engine = NkuplayEngine::new(
            None,
            Sources {
                details: details::Source::new(Some(Box::new(api)), None),
                ..no_sources()
            },
            library::Store::new(None),
            today(),
            at_once,
        );
        engine.account = Account::new(fake, Some(vault), None);
        engine.library.folders.push(FolderEntry {
            url: "file:///E:/lara".into(),
            name: "lara".into(),
            videos: 3,
            series: vec![SeriesEntry {
                key: "lara".into(),
                title: "Lara".into(),
                identity: Some(Identity {
                    anime_id: 18643,
                    title: "再见，拉拉".into(),
                    poster: None,
                }),
                episodes: (1..=3)
                    .map(|number| EpisodeFile {
                        url: url(number),
                        name: format!("{number:02}.mkv"),
                        episode: Some(number),
                    })
                    .collect(),
            }],
        });
        engine.publish_account();
        engine
    }

    #[test]
    fn a_token_signs_in_and_the_watching_list_comes_down() {
        let fake = Arc::new(Fake::default());
        fake.collections.lock().unwrap().push(doing(2));
        let vault = Arc::new(Memory::default());
        let mut engine = engine(fake.clone(), vault.clone());
        assert_eq!(engine.state.account_phase, AccountPhase::SignedOut);
        engine.sign_in_with_token_at(" good \n".into()).unwrap();
        assert_eq!(engine.state.account_phase, AccountPhase::Checking);
        engine.wake();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedIn);
        assert_eq!(engine.state.account_name, "Sai");
        assert_eq!(vault.load().unwrap().access, "good");
        let shows = &engine.state.account_watching;
        assert_eq!(shows.len(), 1);
        assert_eq!(
            (shows[0].title.as_str(), shows[0].watched, shows[0].total),
            ("再见，拉拉", 2, 12)
        );
        assert!(!engine.state.account_synced.is_empty());
        assert_eq!(fake.calls()[0], "me good");
    }

    #[test]
    fn a_bad_token_says_so() {
        let fake = Arc::new(Fake::default());
        let mut engine = engine(fake, Arc::new(Memory::default()));
        engine.sign_in_with_token_at("bad".into()).unwrap();
        engine.wake();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedOut);
        assert_eq!(engine.state.account_problem, "令牌无效");
    }

    #[test]
    fn a_finished_episode_is_marked_on_bangumi() {
        let fake = Arc::new(Fake::default());
        let mut engine = engine(fake.clone(), Arc::new(Memory::default()));
        engine.sign_in_with_token_at("good".into()).unwrap();
        engine.wake();
        engine.account_finished(&[url(2)]);
        assert_eq!(
            engine.account.saved.pending,
            [Pending {
                anime_id: 18643,
                number: 2
            }]
        );
        // 到时候了就发。
        engine.account_timer(Instant::now() + PUSH_AFTER);
        engine.wake();
        let calls = fake.calls();
        assert!(calls.contains(&format!("set {LARA} 3")), "{calls:?}");
        assert!(calls.contains(&format!("mark {LARA} [1002]")), "{calls:?}");
        assert!(engine.account.saved.pending.is_empty());
        assert_eq!(engine.account.saved.subjects.get(&18643), Some(&LARA));
    }

    #[test]
    fn a_collection_already_watched_is_left_as_it_is() {
        let fake = Arc::new(Fake::default());
        let mut done = doing(12);
        done.kind = 2;
        *fake.mine.lock().unwrap() = Some(done);
        let mut engine = engine(fake.clone(), Arc::new(Memory::default()));
        engine.sign_in_with_token_at("good".into()).unwrap();
        engine.wake();
        engine.account_finished(&[url(1)]);
        engine.account_timer(Instant::now() + PUSH_AFTER);
        engine.wake();
        let calls = fake.calls();
        assert!(
            !calls.iter().any(|call| call.starts_with("set")),
            "{calls:?}"
        );
        assert!(calls.contains(&format!("mark {LARA} [1001]")), "{calls:?}");
    }

    #[test]
    fn episodes_watched_on_bangumi_are_finished_here() {
        let fake = Arc::new(Fake {
            watched: Mutex::new(vec![1, 3]),
            ..Fake::default()
        });
        fake.collections.lock().unwrap().push(doing(2));
        let mut engine = engine(fake, Arc::new(Memory::default()));
        engine.sign_in_with_token_at("good".into()).unwrap();
        engine.wake();
        let finished = |engine: &NkuplayEngine, number| {
            engine
                .library
                .progress
                .get(&url(number))
                .is_some_and(|watched| watched.finished())
        };
        assert!(finished(&engine, 1));
        assert!(!finished(&engine, 2));
        assert!(finished(&engine, 3));
    }

    #[test]
    fn an_expired_token_signs_out() {
        let fake = Arc::new(Fake {
            expired: true,
            ..Fake::default()
        });
        let vault = Arc::new(Memory::default());
        let mut engine = engine(fake, vault.clone());
        engine.sign_in_with_token_at("good".into()).unwrap();
        engine.wake();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedOut);
        assert_eq!(engine.state.account_problem, "登录过期了");
        assert!(vault.load().is_none());
    }

    #[test]
    fn signing_out_forgets_the_account_but_not_the_progress() {
        let fake = Arc::new(Fake {
            watched: Mutex::new(vec![1]),
            ..Fake::default()
        });
        fake.collections.lock().unwrap().push(doing(1));
        let vault = Arc::new(Memory::default());
        let mut engine = engine(fake, vault.clone());
        engine.sign_in_with_token_at("good".into()).unwrap();
        engine.wake();
        engine.sign_out_at().unwrap();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedOut);
        assert!(engine.state.account_watching.is_empty());
        assert_eq!(engine.state.account_name, "");
        assert!(vault.load().is_none());
        assert!(engine.library.progress.contains_key(&url(1)));
    }

    #[test]
    fn the_last_episode_makes_the_show_watched() {
        let fake = Arc::new(Fake {
            watched: Mutex::new((1..=11).collect()),
            ..Fake::default()
        });
        *fake.mine.lock().unwrap() = Some(doing(11));
        let mut engine = engine(fake.clone(), Arc::new(Memory::default()));
        engine.library.folders[0].series[0].episodes[2].episode = Some(12);
        engine.sign_in_with_token_at("good".into()).unwrap();
        engine.wake();
        engine.account_finished(&[url(3)]);
        engine.account_timer(Instant::now() + PUSH_AFTER);
        engine.wake();
        let calls = fake.calls();
        assert!(calls.contains(&format!("mark {LARA} [1012]")), "{calls:?}");
        assert!(calls.contains(&format!("set {LARA} 2")), "{calls:?}");
        assert!(!calls.contains(&format!("set {LARA} 3")), "{calls:?}");
    }

    #[test]
    fn a_show_still_missing_episodes_stays_watching() {
        let fake = Arc::new(Fake::default());
        let mut engine = engine(fake.clone(), Arc::new(Memory::default()));
        engine.sign_in_with_token_at("good".into()).unwrap();
        engine.wake();
        engine.account_finished(&[url(1)]);
        engine.account_timer(Instant::now() + PUSH_AFTER);
        engine.wake();
        let calls = fake.calls();
        assert!(calls.contains(&format!("set {LARA} 3")), "{calls:?}");
        assert!(!calls.contains(&format!("set {LARA} 2")), "{calls:?}");
    }

    #[test]
    fn a_rejected_token_is_renewed_once() {
        let fake = Arc::new(Fake {
            stale: true,
            ..Fake::default()
        });
        let vault = Arc::new(Memory::default());
        let mut engine = engine(fake.clone(), vault.clone());
        engine.take_signed_in(
            engine.account.generation,
            Ok((
                Token {
                    access: "old".into(),
                    refresh: Some("r".into()),
                    expires_at: Some(unix_now() + 3 * 24 * 3600),
                },
                fake.me(&Token::personal("good")).unwrap(),
            )),
        );
        engine.wake();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedIn);
        assert_eq!(engine.state.account_problem, "");
        assert_eq!(vault.load().unwrap().access, "new");
        assert!(fake.calls().contains(&"refresh old".to_string()));
    }

    #[test]
    fn a_token_near_its_end_is_renewed_before_syncing() {
        let fake = Arc::new(Fake::default());
        let vault = Arc::new(Memory::default());
        let mut engine = engine(fake.clone(), vault.clone());
        engine.take_signed_in(
            engine.account.generation,
            Ok((
                Token {
                    access: "soon".into(),
                    refresh: Some("r".into()),
                    expires_at: Some(unix_now() + 3600),
                },
                fake.me(&Token::personal("good")).unwrap(),
            )),
        );
        engine.wake();
        assert_eq!(fake.calls()[1], "refresh soon");
        assert_eq!(vault.load().unwrap().access, "new");
    }

    #[test]
    fn the_browser_comes_back_with_the_code() {
        let listener = TcpListener::bind(("127.0.0.1", 0)).unwrap();
        let port = listener.local_addr().unwrap().port();
        let browser = std::thread::spawn(move || {
            let mut pages = Vec::new();
            for path in [
                "/favicon.ico",
                "/callback?code=x&state=wrong",
                "/callback?code=a%2Bb&state=s1",
            ] {
                let mut stream = TcpStream::connect(("127.0.0.1", port)).unwrap();
                write!(stream, "GET {path} HTTP/1.1\r\nHost: x\r\n\r\n").unwrap();
                let mut page = String::new();
                let _ = stream.read_to_string(&mut page);
                pages.push(page.lines().next().unwrap_or("").to_string());
            }
            pages
        });
        let stop = AtomicBool::new(false);
        assert_eq!(wait_for_code(listener, "s1", &stop), Ok("a+b".to_string()));
        let pages = browser.join().unwrap();
        assert_eq!(
            pages,
            [
                "HTTP/1.1 404 Not Found",
                "HTTP/1.1 400 Bad Request",
                "HTTP/1.1 200 OK"
            ]
        );
    }

    #[test]
    fn oauth_opens_the_browser_and_can_be_cancelled() {
        let fake = Arc::new(Fake::default());
        let mut engine = NkuplayEngine::new(
            None,
            no_sources(),
            library::Store::new(None),
            today(),
            // 等浏览器的任务不做：这里只看命令。
            |_job| {},
        );
        engine.account = Account::new(fake, None, None);
        engine.sign_in_at().unwrap();
        assert_eq!(engine.state.account_phase, AccountPhase::Authorizing);
        assert!(matches!(
            engine.effects.last(),
            Some(Effect::OpenUrl { url }) if url.starts_with("https://bgm.tv/oauth/authorize")
        ));
        engine.cancel_sign_in_at().unwrap();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedOut);
    }

    /// 安卓那样：开始授权，返回授权页地址里的 `state`。
    fn authorize_by_link(engine: &mut NkuplayEngine) -> String {
        engine.account.by_link = true;
        engine.sign_in_at().unwrap();
        assert_eq!(engine.state.account_phase, AccountPhase::Authorizing);
        let Some(Effect::OpenUrl { url }) = engine.effects.last() else {
            panic!("the browser was not opened");
        };
        url.split("state=").nth(1).unwrap().to_string()
    }

    #[test]
    fn the_callback_link_handed_back_signs_in() {
        let fake = Arc::new(Fake::default());
        let mut engine = engine(fake.clone(), Arc::new(Memory::default()));
        // 不在等授权时交回来的不理。
        engine
            .finish_sign_in_at("nkuplay://callback?code=x&state=s")
            .unwrap();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedOut);
        let state = authorize_by_link(&mut engine);
        // 不是这次登录的：接着等。
        engine
            .finish_sign_in_at("nkuplay://callback?code=x&state=other")
            .unwrap();
        assert_eq!(engine.state.account_phase, AccountPhase::Authorizing);
        engine
            .finish_sign_in_at(&format!("nkuplay://callback?code=a%2Bb&state={state}"))
            .unwrap();
        engine.wake();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedIn);
        assert_eq!(fake.calls()[0], "me from-a+b");
    }

    #[test]
    fn a_refused_authorization_handed_back_signs_nobody_in() {
        let fake = Arc::new(Fake::default());
        let mut engine = engine(fake.clone(), Arc::new(Memory::default()));
        let state = authorize_by_link(&mut engine);
        engine
            .finish_sign_in_at(&format!(
                "nkuplay://callback?error=access_denied&state={state}"
            ))
            .unwrap();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedOut);
        assert_eq!(engine.state.account_problem, "没有授权");
        assert!(fake.calls().is_empty());
    }

    #[test]
    fn a_cancelled_authorization_ignores_the_late_callback() {
        let fake = Arc::new(Fake::default());
        let mut engine = engine(fake.clone(), Arc::new(Memory::default()));
        let state = authorize_by_link(&mut engine);
        engine.cancel_sign_in_at().unwrap();
        engine
            .finish_sign_in_at(&format!("nkuplay://callback?code=x&state={state}"))
            .unwrap();
        engine.wake();
        assert_eq!(engine.state.account_phase, AccountPhase::SignedOut);
        assert!(fake.calls().is_empty());
    }
}
