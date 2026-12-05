//! Bangumi 番组计划（`api.bgm.tv`，API v0）的客户端：登录（OAuth 或用户自己生成的令牌）、
//! 读用户的动画收藏和每一集看没看，把一部番加进“在看”、把几集标成看过。
//!
//! 登录有两种：
//!
//! 1. OAuth：用 [`App::authorize_url`] 打开浏览器授权，回调带回 `code`，
//!    再用 [`App::exchange`] 换成 [`Token`]；令牌一周左右过期，用 [`App::refresh`] 续。
//!    应用的 `client_id` 和 `client_secret` 编译时从环境变量读（[`App::built_in`]）。
//! 2. 令牌：用户在 next.bgm.tv 生成的 Access Token，直接当 [`Token::access`] 用，不能续。
//!
//! 调用都会阻塞到服务器应答为止，不要在界面线程上调用。

mod client;
mod error;
mod model;
mod oauth;

pub use client::{Client, DEFAULT_BASE_URL};
pub use error::Error;
pub use model::{
    Collection, CollectionType, Episode, EpisodeCollection, Images, SlimSubject, User,
    subject_id_of,
};
pub use oauth::{App, Token};
