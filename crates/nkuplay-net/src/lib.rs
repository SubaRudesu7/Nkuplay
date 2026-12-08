//! 网络请求走哪条路：设置里填了代理端口就走 `http://127.0.0.1:端口`，没填就直连（用户定：默认直连，
//! 不读环境变量和 Windows 系统代理）。引擎读设置时、用户改端口时调 [`set_port`]；客户端用 [`Agent`]，
//! 端口改了下一次请求就跟着走新的路。
//!
//! 另有设置页“网络 · 诊断”用的两件事：[`reachable`]（一个网站连不连得上）和 [`country`]（出口 IP 在哪个国家）。

use std::sync::atomic::{AtomicU16, Ordering};
use std::sync::{Arc, Mutex, PoisonError};
use std::time::Duration;
use ureq::Proxy;
use ureq::config::ConfigBuilder;
use ureq::typestate::AgentScope;

/// 设置里的代理端口；0 是没填（直连）。
static PORT: AtomicU16 = AtomicU16::new(0);

/// 诊断时每个网站最多等多久。
const PROBE_TIMEOUT: Duration = Duration::from_secs(8);

/// 查出口 IP 国家的地址：应答里有一行 `loc=CN`。
const TRACE_URL: &str = "https://www.cloudflare.com/cdn-cgi/trace";

/// 换成设置里的代理端口；`None` 直连。
pub fn set_port(port: Option<u16>) {
    PORT.store(port.unwrap_or(0), Ordering::Relaxed);
}

/// 现在该走的代理；直连时为空。
pub fn proxy() -> Option<Proxy> {
    proxy_at(PORT.load(Ordering::Relaxed))
}

/// 端口 `port` 的本机代理；0 是直连，为空。
fn proxy_at(port: u16) -> Option<Proxy> {
    if port == 0 {
        return None;
    }
    Proxy::new(&format!("http://127.0.0.1:{port}")).ok()
}

/// 配好代理以外的设置（超时、User-Agent 等）。
type Configure = dyn Fn(ConfigBuilder<AgentScope>) -> ConfigBuilder<AgentScope> + Send + Sync;

/// 跟着代理设置走的 ureq 客户端：端口改了，下一次 [`Agent::get`] 按新端口重新建一个，
/// 没改就一直用同一个（连接可以复用）。
pub struct Agent {
    configure: Arc<Configure>,
    built: Mutex<Option<(u16, ureq::Agent)>>,
}

impl Agent {
    /// `configure` 配代理以外的设置；代理由这里按设置补上。
    pub fn new(
        configure: impl Fn(ConfigBuilder<AgentScope>) -> ConfigBuilder<AgentScope>
        + Send
        + Sync
        + 'static,
    ) -> Self {
        Self {
            configure: Arc::new(configure),
            built: Mutex::new(None),
        }
    }

    /// 按现在的代理设置用的客户端。
    pub fn get(&self) -> ureq::Agent {
        let port = PORT.load(Ordering::Relaxed);
        let mut built = self.built.lock().unwrap_or_else(PoisonError::into_inner);
        if let Some((at, agent)) = built.as_ref()
            && *at == port
        {
            return agent.clone();
        }
        let agent: ureq::Agent = (self.configure)(ureq::Agent::config_builder())
            .proxy(proxy_at(port))
            .build()
            .into();
        *built = Some((port, agent.clone()));
        agent
    }
}

impl Clone for Agent {
    fn clone(&self) -> Self {
        Self {
            configure: Arc::clone(&self.configure),
            built: Mutex::new(None),
        }
    }
}

impl std::fmt::Debug for Agent {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("Agent")
            .field("port", &PORT.load(Ordering::Relaxed))
            .finish_non_exhaustive()
    }
}

/// 诊断用的客户端：按现在的设置走，不管应答是几，等 [`PROBE_TIMEOUT`]。
fn probe() -> ureq::Agent {
    ureq::Agent::config_builder()
        .proxy(proxy())
        .http_status_as_error(false)
        .timeout_global(Some(PROBE_TIMEOUT))
        .user_agent(concat!("nkuplay/", env!("CARGO_PKG_VERSION")))
        .build()
        .into()
}

/// 按现在的设置连得上 `url` 吗：TLS 握手成功、服务器有应答（不管应答是几）就算连得上。会阻塞。
pub fn reachable(url: &str) -> bool {
    probe().get(url).call().is_ok()
}

/// 按现在的设置出去时，出口 IP 在哪个国家（两个大写字母，例如 `CN`）；查不到时为空。会阻塞。
pub fn country() -> Option<String> {
    let mut response = probe().get(TRACE_URL).call().ok()?;
    let text = response.body_mut().read_to_string().ok()?;
    trace_country(&text)
}

/// 从 Cloudflare trace 的应答里找 `loc=XX` 那一行。
fn trace_country(text: &str) -> Option<String> {
    text.lines()
        .find_map(|line| line.trim().strip_prefix("loc="))
        .map(|code| code.trim().to_ascii_uppercase())
        .filter(|code| code.len() == 2 && code.chars().all(|c| c.is_ascii_alphabetic()))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn an_empty_port_means_direct() {
        assert!(proxy_at(0).is_none());
        let proxy = proxy_at(7897).unwrap();
        assert_eq!((proxy.host(), proxy.port()), ("127.0.0.1", 7897));
    }

    #[test]
    fn the_agent_is_rebuilt_when_the_port_changes() {
        let agent = Agent::new(|config| config);
        set_port(Some(7897));
        let first = agent.get();
        assert_eq!(first.config().proxy().map(|p| p.port()), Some(7897));
        set_port(None);
        assert!(agent.get().config().proxy().is_none());
    }

    #[test]
    fn the_country_comes_from_the_loc_line() {
        let trace = "fl=1\nh=www.cloudflare.com\nip=1.2.3.4\nloc=cn\ntls=TLSv1.3\n";
        assert_eq!(trace_country(trace).as_deref(), Some("CN"));
        assert_eq!(trace_country("ip=1.2.3.4\n"), None);
        assert_eq!(trace_country("loc=XX1\n"), None);
    }
}
