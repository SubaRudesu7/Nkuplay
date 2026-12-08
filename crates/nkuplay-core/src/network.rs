//! 设置 · 网络的诊断：按现在的设置（填了代理端口走代理，没填直连）测各服务连不连得上，
//! 和出口 IP 在哪个国家（诊断卡的标题“国内网络”“海外网络”）。
//!
//! 一个服务用到的网站都连得上才算可用：例如 TMDB 的资料在 api.tmdb.org、剧照在 image.tmdb.org，
//! 剧照那个连不上时剧照出不来，也算不可用。

use nkuplay_protocol::{NetPlace, NetService, NetStatus};

/// 测网络的那两步，测试时可以换成假的。
pub trait Probe: Send + Sync {
    /// `url` 连不连得上（TLS 握手成功、有应答）。会阻塞。
    fn reachable(&self, url: &str) -> bool;
    /// 出口 IP 在哪个国家（两个大写字母）；查不到时为空。会阻塞。
    fn country(&self) -> Option<String>;
}

/// 真的去连。
pub struct Http;

impl Probe for Http {
    fn reachable(&self, url: &str) -> bool {
        nkuplay_net::reachable(url)
    }

    fn country(&self) -> Option<String> {
        nkuplay_net::country()
    }
}

/// 什么都连不上（测试里没给假的时用）。
pub struct Offline;

impl Probe for Offline {
    fn reachable(&self, _url: &str) -> bool {
        false
    }

    fn country(&self) -> Option<String> {
        None
    }
}

/// 诊断卡上的服务和各自要连的网站，按显示的顺序。
pub const SERVICES: [(&str, &[&str]); 4] = [
    // 弹弹play 的接口和新番海报。
    (
        "弹弹play",
        &[
            "https://api.dandanplay.net/",
            "https://assets.anixplayer.net/",
        ],
    ),
    // 资料和剧照。
    (
        "TMDB",
        &["https://api.tmdb.org/", "https://image.tmdb.org/"],
    ),
    // 接口和 OAuth 登录。
    ("Bangumi", &["https://api.bgm.tv/", "https://bgm.tv/"]),
    // bangumi-data。
    ("放送时间", &["https://unpkg.com/"]),
];

/// 测一遍的结果。
#[derive(Clone, Debug, PartialEq)]
pub struct Report {
    pub place: NetPlace,
    /// 和 [`SERVICES`] 一一对应。
    pub ok: Vec<bool>,
}

/// 测一遍：所有网站和国家同时测，最慢的那个决定要多久。会阻塞。
pub fn check(probe: &dyn Probe) -> Report {
    std::thread::scope(|scope| {
        let country = scope.spawn(|| probe.country());
        let pending: Vec<Vec<_>> = SERVICES
            .iter()
            .map(|(_, urls)| {
                urls.iter()
                    .map(|url| scope.spawn(move || probe.reachable(url)))
                    .collect()
            })
            .collect();
        let ok = pending
            .into_iter()
            .map(|hosts| {
                // 没测完的那些离开 scope 时也会等完。
                hosts.into_iter().all(|host| host.join().unwrap_or(false))
            })
            .collect();
        Report {
            place: place(country.join().ok().flatten().as_deref()),
            ok,
        }
    })
}

/// 出口 IP 的国家换成诊断卡的标题。
pub fn place(country: Option<&str>) -> NetPlace {
    match country {
        Some("CN") => NetPlace::Domestic,
        Some(_) => NetPlace::Abroad,
        None => NetPlace::Unknown,
    }
}

/// 诊断卡的各行：`ok` 为空时都写“检测中”。
pub fn services(ok: Option<&[bool]>) -> Vec<NetService> {
    SERVICES
        .iter()
        .enumerate()
        .map(|(at, (name, _))| NetService {
            id: at as i64 + 1,
            name: name.to_string(),
            status: match ok.and_then(|ok| ok.get(at)) {
                None => NetStatus::Checking,
                Some(true) => NetStatus::Ok,
                Some(false) => NetStatus::Down,
            },
        })
        .collect()
}

#[cfg(test)]
pub(crate) mod tests {
    use super::*;

    /// 假的网络：列出的网站连不上，国家是给定的。
    pub struct FakeProbe {
        pub down: Vec<&'static str>,
        pub country: Option<&'static str>,
    }

    impl Probe for FakeProbe {
        fn reachable(&self, url: &str) -> bool {
            !self.down.iter().any(|down| url.contains(down))
        }

        fn country(&self) -> Option<String> {
            self.country.map(str::to_string)
        }
    }

    #[test]
    fn a_service_needs_every_site_it_uses() {
        // 剧照的网站连不上，TMDB 就算不可用。
        let probe = FakeProbe {
            down: vec!["image.tmdb.org", "bgm.tv"],
            country: Some("CN"),
        };
        let report = check(&probe);
        assert_eq!(report.ok, vec![true, false, false, true]);
        assert_eq!(report.place, NetPlace::Domestic);
    }

    #[test]
    fn the_title_says_where_the_exit_is() {
        assert_eq!(place(Some("CN")), NetPlace::Domestic);
        assert_eq!(place(Some("JP")), NetPlace::Abroad);
        assert_eq!(place(None), NetPlace::Unknown);
    }

    #[test]
    fn rows_say_checking_until_there_is_a_result() {
        let rows = services(None);
        assert_eq!(
            rows.iter().map(|row| row.name.as_str()).collect::<Vec<_>>(),
            ["弹弹play", "TMDB", "Bangumi", "放送时间"]
        );
        assert!(rows.iter().all(|row| row.status == NetStatus::Checking));
        let rows = services(Some(&[true, false, false, true]));
        assert_eq!(rows[1].status, NetStatus::Down);
        assert_eq!(rows[3].status, NetStatus::Ok);
    }
}
