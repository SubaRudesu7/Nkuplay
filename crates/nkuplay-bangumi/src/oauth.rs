//! OAuth 登录：打开授权页、用回调带回的 `code` 换令牌、令牌过期前续期。

use crate::client::{USER_AGENT, answer, encode};
use crate::error::Error;
use serde::{Deserialize, Serialize};
use std::time::{Duration, SystemTime, UNIX_EPOCH};

/// 授权页和换令牌的地址在 bgm.tv 上，不在 api.bgm.tv。
const AUTHORIZE_URL: &str = "https://bgm.tv/oauth/authorize";
const TOKEN_URL: &str = "https://bgm.tv/oauth/access_token";
const TIMEOUT: Duration = Duration::from_secs(20);

/// 在 bgm.tv/dev/app 注册的应用。
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct App {
    pub client_id: String,
    pub client_secret: String,
}

/// 登录得到的令牌。令牌登录的没有 `refresh` 和 `expires_at`。
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct Token {
    pub access: String,
    #[serde(default)]
    pub refresh: Option<String>,
    /// 什么时候过期（Unix 秒）。
    #[serde(default)]
    pub expires_at: Option<u64>,
}

impl Token {
    /// 用户自己生成的令牌。
    pub fn personal(access: impl Into<String>) -> Self {
        Self {
            access: access.into().trim().to_string(),
            refresh: None,
            expires_at: None,
        }
    }

    /// 离过期不到一天了（能续的才算）。
    pub fn due(&self, now: u64) -> bool {
        self.refresh.is_some() && self.expires_at.is_some_and(|at| at <= now + 24 * 3600)
    }
}

#[derive(Deserialize)]
struct TokenBody {
    access_token: String,
    #[serde(default)]
    refresh_token: Option<String>,
    #[serde(default)]
    expires_in: Option<u64>,
}

impl App {
    /// 编译时从环境变量读；没有时为空。Windows 用 `BANGUMI_APP_ID`、`BANGUMI_APP_SECRET`
    /// （回调 `http://127.0.0.1:61423/callback`）；安卓是另注册的应用（回调 `nkuplay://callback`），
    /// 用 `BANGUMI_ANDROID_APP_ID`、`BANGUMI_ANDROID_APP_SECRET`。
    pub fn built_in() -> Option<Self> {
        #[cfg(target_os = "android")]
        let (id, secret) = (
            option_env!("BANGUMI_ANDROID_APP_ID"),
            option_env!("BANGUMI_ANDROID_APP_SECRET"),
        );
        #[cfg(not(target_os = "android"))]
        let (id, secret) = (
            option_env!("BANGUMI_APP_ID"),
            option_env!("BANGUMI_APP_SECRET"),
        );
        Self::from_parts(id, secret)
    }

    fn from_parts(id: Option<&str>, secret: Option<&str>) -> Option<Self> {
        let present = |value: Option<&str>| {
            value
                .map(str::trim)
                .filter(|value| !value.is_empty())
                .map(str::to_string)
        };
        Some(Self {
            client_id: present(id)?,
            client_secret: present(secret)?,
        })
    }

    /// 授权页的地址；用户同意后浏览器转到 `redirect`，带着 `code` 和原样的 `state`。
    pub fn authorize_url(&self, redirect: &str, state: &str) -> String {
        format!(
            "{AUTHORIZE_URL}?client_id={}&response_type=code&redirect_uri={}&state={}",
            encode(&self.client_id),
            encode(redirect),
            encode(state)
        )
    }

    /// 用回调带回的 `code` 换令牌。
    pub fn exchange(&self, code: &str, redirect: &str) -> Result<Token, Error> {
        self.token(&[
            ("grant_type", "authorization_code"),
            ("code", code),
            ("redirect_uri", redirect),
        ])
    }

    /// 续期：换一个新的令牌。
    pub fn refresh(&self, token: &Token, redirect: &str) -> Result<Token, Error> {
        let refresh = token.refresh.as_deref().ok_or(Error::Unauthorized)?;
        self.token(&[
            ("grant_type", "refresh_token"),
            ("refresh_token", refresh),
            ("redirect_uri", redirect),
        ])
    }

    fn token(&self, form: &[(&str, &str)]) -> Result<Token, Error> {
        let agent: ureq::Agent = ureq::Agent::config_builder()
            // 设置里填了代理端口就走代理，没填直连。
            .proxy(nkuplay_net::proxy())
            .http_status_as_error(false)
            .timeout_global(Some(TIMEOUT))
            .user_agent(USER_AGENT)
            .build()
            .into();
        let mut fields = vec![
            ("client_id", self.client_id.as_str()),
            ("client_secret", self.client_secret.as_str()),
        ];
        fields.extend_from_slice(form);
        let body: TokenBody = answer(agent.post(TOKEN_URL).send_form(fields))?;
        let now = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_or(0, |since| since.as_secs());
        Ok(Token {
            access: body.access_token,
            refresh: body.refresh_token,
            expires_at: body.expires_in.map(|seconds| now + seconds),
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_authorize_url_carries_the_redirect_and_state() {
        let app = App::from_parts(Some("bgm123"), Some("secret")).unwrap();
        assert_eq!(
            app.authorize_url("http://127.0.0.1:61423/callback", "a b"),
            "https://bgm.tv/oauth/authorize?client_id=bgm123&response_type=code\
             &redirect_uri=http%3A%2F%2F127.0.0.1%3A61423%2Fcallback&state=a%20b"
        );
    }

    #[test]
    fn both_parts_are_needed() {
        assert_eq!(App::from_parts(Some("id"), Some("  ")), None);
        assert_eq!(App::from_parts(None, Some("secret")), None);
    }

    #[test]
    fn only_a_renewable_token_comes_due() {
        let mut token = Token::personal(" abc \n");
        assert_eq!(token.access, "abc");
        let at = 1_000_000;
        token.expires_at = Some(at);
        assert!(!token.due(at));
        token.refresh = Some("r".into());
        assert!(token.due(at));
        assert!(!token.due(at - 24 * 3600 - 1));
    }
}
