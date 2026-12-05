//! 带令牌访问 `api.bgm.tv/v0`。

use crate::error::Error;
use crate::model::{Collection, CollectionType, Episode, EpisodeCollection, Paged, User};
use serde::de::DeserializeOwned;
use std::time::Duration;

/// Bangumi API 的地址。
pub const DEFAULT_BASE_URL: &str = "https://api.bgm.tv";

/// Bangumi 要求 User-Agent 写明是哪个应用、在哪里。
pub(crate) const USER_AGENT: &str = concat!(
    "SubaRudesu7/Nkuplay/",
    env!("CARGO_PKG_VERSION"),
    " (https://github.com/SubaRudesu7/Nkuplay)"
);
const TIMEOUT: Duration = Duration::from_secs(20);
/// 分页读的时候每页几条、最多读几页。
const PAGE: i64 = 50;
const MAX_PAGES: i64 = 20;

/// 带着一个令牌的客户端。
pub struct Client {
    base_url: String,
    token: String,
    agent: ureq::Agent,
}

impl Client {
    pub fn new(token: impl Into<String>) -> Self {
        Self::with_base_url(token, DEFAULT_BASE_URL)
    }

    pub fn with_base_url(token: impl Into<String>, base_url: impl Into<String>) -> Self {
        let agent = ureq::Agent::config_builder()
            // 环境变量或 Windows 系统代理；都没有就直连。
            .proxy(nkuplay_net::proxy())
            .http_status_as_error(false)
            .timeout_global(Some(TIMEOUT))
            .user_agent(USER_AGENT)
            .build()
            .into();
        Self {
            base_url: base_url.into().trim_end_matches('/').to_string(),
            token: token.into(),
            agent,
        }
    }

    /// 令牌是谁的。令牌不对时是 [`Error::Unauthorized`]。
    pub fn me(&self) -> Result<User, Error> {
        self.get("/v0/me", &[])
    }

    /// `username` 的动画收藏，`kind` 为空时是全部类型；按最后改动从新到旧。
    pub fn collections(
        &self,
        username: &str,
        kind: Option<CollectionType>,
    ) -> Result<Vec<Collection>, Error> {
        let path = format!("/v0/users/{}/collections", encode(username));
        let kind = kind.map(|kind| kind.code().to_string());
        self.all(|offset, limit| {
            let mut query = vec![("subject_type", "2".to_string())];
            if let Some(kind) = &kind {
                query.push(("type", kind.clone()));
            }
            query.push(("limit", limit.to_string()));
            query.push(("offset", offset.to_string()));
            self.get(&path, &query)
        })
    }

    /// 自己对条目 `subject_id` 的收藏；没收藏时为空。
    pub fn collection(&self, subject_id: i64) -> Result<Option<Collection>, Error> {
        match self.get(&format!("/v0/users/-/collections/{subject_id}"), &[]) {
            Ok(collection) => Ok(Some(collection)),
            Err(Error::Status { code: 404, .. }) => Ok(None),
            Err(error) => Err(error),
        }
    }

    /// 收藏条目 `subject_id`，或改成 `kind`。
    pub fn set_collection(&self, subject_id: i64, kind: CollectionType) -> Result<(), Error> {
        let body = format!(r#"{{"type":{}}}"#, kind.code());
        self.send(
            "POST",
            &format!("/v0/users/-/collections/{subject_id}"),
            body,
        )
    }

    /// 条目 `subject_id` 的正片。
    pub fn episodes(&self, subject_id: i64) -> Result<Vec<Episode>, Error> {
        let subject = subject_id.to_string();
        self.all(|offset, limit| {
            self.get(
                "/v0/episodes",
                &[
                    ("subject_id", subject.clone()),
                    ("type", "0".into()),
                    ("limit", limit.to_string()),
                    ("offset", offset.to_string()),
                ],
            )
        })
    }

    /// 自己对条目 `subject_id` 每一集正片的收藏（看没看）。
    pub fn episode_collections(&self, subject_id: i64) -> Result<Vec<EpisodeCollection>, Error> {
        let path = format!("/v0/users/-/collections/{subject_id}/episodes");
        self.all(|offset, limit| {
            self.get(
                &path,
                &[
                    ("episode_type", "0".into()),
                    ("limit", limit.to_string()),
                    ("offset", offset.to_string()),
                ],
            )
        })
    }

    /// 把条目 `subject_id` 的这几集标成看过（条目要先收藏）。
    pub fn mark_watched(&self, subject_id: i64, episode_ids: &[i64]) -> Result<(), Error> {
        if episode_ids.is_empty() {
            return Ok(());
        }
        let ids: Vec<String> = episode_ids.iter().map(i64::to_string).collect();
        let body = format!(r#"{{"episode_id":[{}],"type":2}}"#, ids.join(","));
        self.send(
            "PATCH",
            &format!("/v0/users/-/collections/{subject_id}/episodes"),
            body,
        )
    }

    /// 一页页读完（最多 [`MAX_PAGES`] 页）。
    fn all<T>(&self, page: impl Fn(i64, i64) -> Result<Paged<T>, Error>) -> Result<Vec<T>, Error> {
        let mut items = Vec::new();
        for at in 0..MAX_PAGES {
            let got = page(at * PAGE, PAGE)?;
            let count = got.data.len() as i64;
            items.extend(got.data);
            if count < PAGE || items.len() as i64 >= got.total {
                break;
            }
        }
        Ok(items)
    }

    fn get<T: DeserializeOwned>(&self, path: &str, query: &[(&str, String)]) -> Result<T, Error> {
        let mut request = self
            .agent
            .get(format!("{}{path}", self.base_url))
            .header("Accept", "application/json");
        // 没有令牌时只能读公开的（例如条目的剧集）。
        if !self.token.is_empty() {
            request = request.header("Authorization", format!("Bearer {}", self.token));
        }
        for (name, value) in query {
            request = request.query(*name, value);
        }
        answer(request.call())
    }

    /// 发一个不要应答内容的请求（POST、PATCH）。
    fn send(&self, method: &str, path: &str, body: String) -> Result<(), Error> {
        let url = format!("{}{path}", self.base_url);
        let request = match method {
            "PATCH" => self.agent.patch(url),
            _ => self.agent.post(url),
        };
        let response = request
            .header("Authorization", format!("Bearer {}", self.token))
            .header("Content-Type", "application/json")
            .send(body);
        status(response).map(|_| ())
    }
}

/// 读应答：2xx 的按 JSON 读出来。
pub(crate) fn answer<T: DeserializeOwned>(
    response: Result<ureq::http::Response<ureq::Body>, ureq::Error>,
) -> Result<T, Error> {
    let mut response = status(response)?;
    let body = response
        .body_mut()
        .read_to_string()
        .map_err(|error| Error::Transport(error.to_string()))?;
    serde_json::from_str(&body).map_err(|error| Error::Decode(error.to_string()))
}

/// 不是 2xx 的变成错误，带上应答里的说明。
fn status(
    response: Result<ureq::http::Response<ureq::Body>, ureq::Error>,
) -> Result<ureq::http::Response<ureq::Body>, Error> {
    let mut response = response.map_err(|error| Error::Transport(error.to_string()))?;
    let code = response.status().as_u16();
    if (200..300).contains(&code) {
        return Ok(response);
    }
    if code == 401 {
        return Err(Error::Unauthorized);
    }
    let mut reason = response.body_mut().read_to_string().unwrap_or_default();
    reason.truncate(reason.floor_char_boundary(300));
    Err(Error::Status { code, reason })
}

/// 百分号编码：字母、数字和 `-_.~` 以外的字节都编码。
pub(crate) fn encode(text: &str) -> String {
    let mut out = String::new();
    for byte in text.bytes() {
        if byte.is_ascii_alphanumeric() || matches!(byte, b'-' | b'_' | b'.' | b'~') {
            out.push(byte as char);
        } else {
            out.push_str(&format!("%{byte:02X}"));
        }
    }
    out
}
