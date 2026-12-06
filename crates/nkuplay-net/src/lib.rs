//! 网络请求走哪个代理：先看环境变量（`HTTPS_PROXY`、`ALL_PROXY` 等，和 ureq 默认的一样），
//! 没有就用 Windows 的系统代理（“设置 → 网络 → 代理”里手动设的那个，Clash 等开“系统代理”时写的也是它），
//! 都没有就直连。每次建客户端时读，用户中途开关代理以后新建的客户端就跟着变。

use ureq::Proxy;

/// 现在该走的代理；直连时为空。
pub fn proxy() -> Option<Proxy> {
    Proxy::try_from_env().or_else(|| system().and_then(|address| Proxy::new(&address).ok()))
}

/// Windows 系统代理的地址（`http://host:port` 或 `socks5://host:port`）；没开时为空。
#[cfg(windows)]
fn system() -> Option<String> {
    let settings = r"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    if registry::dword(settings, "ProxyEnable")? == 0 {
        return None;
    }
    address(&registry::string(settings, "ProxyServer")?)
}

#[cfg(not(windows))]
fn system() -> Option<String> {
    None
}

/// 系统代理设置里的 `ProxyServer` 换成代理地址。它可能是一个 `host:port`（所有协议都用它），
/// 也可能按协议分开写：`http=host:port;https=host:port;socks=host:port`。先用 https 的，再 http，最后 socks。
fn address(server: &str) -> Option<String> {
    let server = server.trim();
    if server.is_empty() {
        return None;
    }
    if !server.contains('=') {
        let first = server.split(';').next()?.trim();
        return Some(with_scheme(first, "http"));
    }
    let entry = |name: &str| {
        server.split(';').find_map(|part| {
            let (key, value) = part.split_once('=')?;
            (key.trim().eq_ignore_ascii_case(name) && !value.trim().is_empty())
                .then(|| value.trim().to_string())
        })
    };
    entry("https")
        .or_else(|| entry("http"))
        .map(|value| with_scheme(&value, "http"))
        .or_else(|| entry("socks").map(|value| with_scheme(&value, "socks5")))
}

/// 没写协议的补上 `scheme://`。
fn with_scheme(address: &str, scheme: &str) -> String {
    if address.contains("://") {
        address.to_string()
    } else {
        format!("{scheme}://{address}")
    }
}

#[cfg(windows)]
mod registry {
    use windows_sys::Win32::Foundation::ERROR_SUCCESS;
    use windows_sys::Win32::System::Registry::{
        HKEY_CURRENT_USER, RRF_RT_REG_DWORD, RRF_RT_REG_SZ, RegGetValueW,
    };

    fn wide(text: &str) -> Vec<u16> {
        text.encode_utf16().chain(std::iter::once(0)).collect()
    }

    /// 当前用户的 `key` 下 DWORD 值 `name`；没有时为空。
    pub fn dword(key: &str, name: &str) -> Option<u32> {
        let (key, name) = (wide(key), wide(name));
        let mut value = 0u32;
        let mut size = std::mem::size_of::<u32>() as u32;
        // SAFETY：传进去的字符串以 0 结尾，缓冲区和它的大小对得上。
        let status = unsafe {
            RegGetValueW(
                HKEY_CURRENT_USER,
                key.as_ptr(),
                name.as_ptr(),
                RRF_RT_REG_DWORD,
                std::ptr::null_mut(),
                (&mut value as *mut u32).cast(),
                &mut size,
            )
        };
        (status == ERROR_SUCCESS).then_some(value)
    }

    /// 当前用户的 `key` 下字符串值 `name`；没有时为空。
    pub fn string(key: &str, name: &str) -> Option<String> {
        let (key, name) = (wide(key), wide(name));
        let mut buffer = vec![0u16; 1024];
        let mut size = (buffer.len() * 2) as u32;
        // SAFETY：同上；`size` 是缓冲区的字节数，返回时是写进去的字节数（含结尾的 0）。
        let status = unsafe {
            RegGetValueW(
                HKEY_CURRENT_USER,
                key.as_ptr(),
                name.as_ptr(),
                RRF_RT_REG_SZ,
                std::ptr::null_mut(),
                buffer.as_mut_ptr().cast(),
                &mut size,
            )
        };
        if status != ERROR_SUCCESS {
            return None;
        }
        let length = (size as usize / 2).saturating_sub(1).min(buffer.len());
        Some(String::from_utf16_lossy(&buffer[..length]))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn one_address_is_used_for_everything() {
        assert_eq!(
            address("127.0.0.1:7897").as_deref(),
            Some("http://127.0.0.1:7897")
        );
        assert_eq!(address("  "), None);
    }

    #[test]
    fn per_protocol_addresses_prefer_https() {
        assert_eq!(
            address("http=a:1;https=b:2;socks=c:3").as_deref(),
            Some("http://b:2")
        );
        assert_eq!(address("ftp=a:1;http=d:4").as_deref(), Some("http://d:4"));
        assert_eq!(address("socks=c:3").as_deref(), Some("socks5://c:3"));
    }

    #[test]
    fn the_proxy_can_be_built_from_the_address() {
        let proxy = Proxy::new(&address("127.0.0.1:7897").unwrap()).unwrap();
        assert_eq!((proxy.host(), proxy.port()), ("127.0.0.1", 7897));
    }
}
