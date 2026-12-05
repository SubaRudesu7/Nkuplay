use std::fmt;

/// 调用 Bangumi 没有得到结果的原因。
#[derive(Debug)]
pub enum Error {
    /// 构建时没有提供 OAuth 应用的 client_id 和 client_secret。
    MissingCredentials,
    /// 请求没有到达服务器，或应答没有传回来。
    Transport(String),
    /// 令牌无效或过期了（401）。
    Unauthorized,
    /// 服务器拒绝了请求；`reason` 是应答里的说明。
    Status { code: u16, reason: String },
    /// 应答不是文档里描述的 JSON。
    Decode(String),
}

impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Error::MissingCredentials => {
                write!(f, "this build has no Bangumi client_id and client_secret")
            }
            Error::Transport(reason) => write!(f, "Bangumi could not be reached: {reason}"),
            Error::Unauthorized => write!(f, "the Bangumi token is invalid or expired"),
            Error::Status { code, reason } => write!(f, "Bangumi answered {code}: {reason}"),
            Error::Decode(reason) => write!(f, "unexpected answer from Bangumi: {reason}"),
        }
    }
}

impl std::error::Error for Error {}
