//! 新番的播出时间：弹弹play 只给到星期几，几点来自 bangumi-data（CC BY 4.0）。
//!
//! 整份数据有好几兆，只留下还在播的作品的名字、编号和时间，存进缓存文件夹，几天更新一次。
//! 对作品先按编号：弹弹play 的作品编号就是 AniDB 编号，对 bangumi-data 的 `anidb`；对不上的再用
//! 弹弹play 详情里 Bangumi.tv 链接的条目编号对 `bangumi`；都对不上才按名字对。

use chrono::{DateTime, Utc};
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, HashMap};
use std::io::Read;
use std::path::PathBuf;
use std::time::Duration;

const URL: &str = "https://unpkg.com/bangumi-data@0.3/dist/data.json";
const CACHE_FILE: &str = "airtimes.json";
/// 按季存的 Bangumi 条目编号（[`Subjects`]）。
const SUBJECTS_FILE: &str = "airtimes-subjects.json";
/// 缓存的格式；改了就加一，旧格式的缓存当作没有、重新取。
const FORMAT: u32 = 2;
/// 整份数据最大多少字节；超过的不要。
const MAX_DATA: u64 = 64 * 1024 * 1024;
/// 缓存多久算旧（秒）：三天。
const FRESH: u64 = 3 * 24 * 60 * 60;
/// 只要最近这么久（秒）开播的：更早的作品，开播时的时间多半已经不准。
const RECENT: i64 = 366 * 24 * 60 * 60;
/// 一次取不下来时试几次。
const ATTEMPTS: usize = 3;
/// 名字只对上开头时，开头至少要有几个字。
const MIN_PREFIX: usize = 4;

/// 取 bangumi-data 的那一步，测试时可以换成假的。
pub trait Api: Send + Sync {
    fn data(&self) -> Result<Vec<u8>, String>;
}

/// 真的 bangumi-data。
struct Http;

impl Api for Http {
    fn data(&self) -> Result<Vec<u8>, String> {
        let agent: ureq::Agent = ureq::Agent::config_builder()
            // 设置里填了代理端口就走代理，没填直连。
            .proxy(nkuplay_net::proxy())
            .timeout_global(Some(Duration::from_secs(60)))
            .user_agent(concat!("nkuplay/", env!("CARGO_PKG_VERSION")))
            .build()
            .into();
        let response = agent.get(URL).call().map_err(|error| error.to_string())?;
        let mut bytes = Vec::new();
        response
            .into_body()
            .into_reader()
            .take(MAX_DATA)
            .read_to_end(&mut bytes)
            .map_err(|error| error.to_string())?;
        Ok(bytes)
    }
}

#[derive(Deserialize)]
struct Data {
    items: Vec<Item>,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct Item {
    title: String,
    #[serde(default)]
    title_translate: HashMap<String, Vec<String>>,
    #[serde(default)]
    begin: String,
    #[serde(default)]
    broadcast: Option<String>,
    #[serde(default)]
    end: String,
    /// 各资料站上的编号，例如 `{"site": "anidb", "id": "19955"}`。
    #[serde(default)]
    sites: Vec<Site>,
}

#[derive(Deserialize)]
struct Site {
    site: String,
    /// 有的站没有编号，写的是 `null`。
    #[serde(default)]
    id: Option<String>,
}

/// 一部作品的名字（[`key`]）、编号和第一次播出的时刻（Unix 秒），之后每周同一时刻播出。
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
struct Slot {
    names: Vec<String>,
    begin: i64,
    /// AniDB 的编号（和弹弹play 的作品编号一样）；没有时为空。
    anidb: Option<i64>,
    /// Bangumi 的条目编号；没有时为空。
    bangumi: Option<i64>,
}

/// 还在播的作品的播出时间。
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct Table {
    /// 缓存的格式（[`FORMAT`]）。不给默认值：旧缓存没有这一项，读出来就失败。
    format: u32,
    /// 取到的时间（Unix 秒）。
    fetched: u64,
    slots: Vec<Slot>,
}

/// 比较用的名字：去掉标点和空白，转小写；“第二期”“第2季”和“第二季”算一样（汉字数字和全角数字都换成半角数字）。
fn key(title: &str) -> String {
    let chars: Vec<char> = title
        .chars()
        .filter(|c| c.is_alphanumeric())
        .flat_map(char::to_lowercase)
        .map(|c| match c {
            '期' => '季',
            '０'..='９' => char::from_digit(c as u32 - '０' as u32, 10).unwrap_or(c),
            _ => c,
        })
        .collect();
    let mut out = String::new();
    let mut at = 0;
    while at < chars.len() {
        let run = chars[at..]
            .iter()
            .take_while(|c| digit(**c).is_some() || **c == '十')
            .count();
        if run == 0 {
            out.push(chars[at]);
            at += 1;
            continue;
        }
        let numerals = &chars[at..at + run];
        match number(numerals) {
            Some(value) => out.push_str(&value.to_string()),
            None => out.extend(numerals),
        }
        at += run;
    }
    out
}

/// 一个汉字数字（零到九）的值。
fn digit(c: char) -> Option<u32> {
    "零一二三四五六七八九"
        .chars()
        .position(|each| each == c)
        .map(|at| at as u32)
}

/// 一串汉字数字的值，认到九十九：“二”“十”“十二”“二十”“二十三”；别的写法（例如“一二”）为空，照原样留着。
fn number(numerals: &[char]) -> Option<u32> {
    let Some(ten) = numerals.iter().position(|c| *c == '十') else {
        return match numerals {
            [one] => digit(*one),
            _ => None,
        };
    };
    let nonzero = |part: &[char], empty: u32| match part {
        [] => Some(empty),
        [one] => digit(*one).filter(|value| *value > 0),
        _ => None,
    };
    Some(nonzero(&numerals[..ten], 1)? * 10 + nonzero(&numerals[ten + 1..], 0)?)
}

fn moment(text: &str) -> Option<i64> {
    Some(DateTime::parse_from_rfc3339(text).ok()?.timestamp())
}

impl Item {
    /// 第一次播出的时刻：有每周的播出时间（`R/<时刻>/P7D`）就用它。
    fn first(&self) -> Option<i64> {
        self.broadcast
            .as_deref()
            .and_then(|text| moment(text.split('/').nth(1)?))
            .or_else(|| moment(&self.begin))
    }

    /// 资料站 `site`（`anidb`、`bangumi`）上的编号；没有时为空。
    fn id_on(&self, site: &str) -> Option<i64> {
        self.sites
            .iter()
            .find(|each| each.site == site)
            .and_then(|each| each.id.as_deref()?.trim().parse().ok())
            .filter(|id| *id > 0)
    }
}

impl Table {
    /// 从 bangumi-data 的 JSON 里留下 `now`（Unix 秒）时还在播的。
    fn read(bytes: &[u8], now: u64) -> Result<Self, String> {
        let data: Data = serde_json::from_slice(bytes).map_err(|error| error.to_string())?;
        let at = now as i64;
        let slots = data
            .items
            .iter()
            .filter(|item| moment(&item.end).is_none_or(|end| end > at))
            .filter_map(|item| {
                let begin = item.first().filter(|begin| at - begin < RECENT)?;
                let chinese = ["zh-Hans", "zh-Hant"]
                    .iter()
                    .filter_map(|language| item.title_translate.get(*language))
                    .flatten();
                let mut names: Vec<String> = std::iter::once(&item.title)
                    .chain(chinese)
                    .map(|name| key(name))
                    .filter(|name| !name.is_empty())
                    .collect();
                names.dedup();
                Some(Slot {
                    names,
                    begin,
                    anidb: item.id_on("anidb"),
                    bangumi: item.id_on("bangumi"),
                })
            })
            .collect();
        Ok(Self {
            format: FORMAT,
            fetched: now,
            slots,
        })
    }

    /// 在 `now`（Unix 秒）时还算不算新。
    pub fn fresh(&self, now: u64) -> bool {
        now.saturating_sub(self.fetched) < FRESH
    }

    /// 还没有播出时间（没取到过）。
    pub fn is_empty(&self) -> bool {
        self.slots.is_empty()
    }

    /// 弹弹play 的作品 `anime_id`（就是 AniDB 编号）在 bangumi-data 里有没有。
    pub fn knows_anidb(&self, anime_id: i64) -> bool {
        self.slots.iter().any(|slot| slot.anidb == Some(anime_id))
    }

    /// 弹弹play 的作品 `anime_id` 第一次播出的时刻；对不上时为空。先按 AniDB 编号，再按 Bangumi 条目编号
    /// `subject`（弹弹play 详情里 Bangumi.tv 链接的；不知道时为空），都对不上才按名字 `title`：
    /// 先找一样的名字，再找开头一样的。
    pub fn first_airing(
        &self,
        anime_id: i64,
        subject: Option<i64>,
        title: &str,
    ) -> Option<DateTime<Utc>> {
        let by_id = self
            .slots
            .iter()
            .find(|slot| slot.anidb == Some(anime_id))
            .or_else(|| {
                let subject = subject?;
                self.slots.iter().find(|slot| slot.bangumi == Some(subject))
            });
        let slot = by_id.or_else(|| self.by_name(title))?;
        DateTime::from_timestamp(slot.begin, 0)
    }

    fn by_name(&self, title: &str) -> Option<&Slot> {
        let wanted = key(title);
        let exact = self.slots.iter().find(|slot| slot.names.contains(&wanted));
        let alike = |name: &String| {
            let shorter = name.chars().count().min(wanted.chars().count());
            shorter >= MIN_PREFIX
                && (name.starts_with(&wanted) || wanted.starts_with(name.as_str()))
        };
        exact.or_else(|| self.slots.iter().find(|slot| slot.names.iter().any(alike)))
    }
}

/// 这一季按 AniDB 编号对不上的新番各是 Bangumi 的哪个条目（弹弹play 详情里 Bangumi.tv 链接的），
/// 按季存着：链接不会变，每季每部只取一次。
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct Subjects {
    /// 哪一季，例如 `202610`。
    pub season: String,
    /// 弹弹play 的作品编号到 Bangumi 条目编号；0 是详情里没有 Bangumi.tv 链接。
    pub found: BTreeMap<i64, i64>,
}

impl Subjects {
    /// 作品 `anime_id` 的 Bangumi 条目编号；不知道或没有时为空。
    pub fn of(&self, anime_id: i64) -> Option<i64> {
        self.found
            .get(&anime_id)
            .copied()
            .filter(|subject| *subject > 0)
    }
}

/// 播出时间的来源：向 bangumi-data 取，并存进缓存文件夹。
pub struct Source {
    /// 不联网时为 `None`（测试里）。
    api: Option<Box<dyn Api>>,
    /// 缓存文件夹；没有时不缓存。
    cache: Option<PathBuf>,
}

impl Source {
    pub fn new(api: Option<Box<dyn Api>>, cache: Option<PathBuf>) -> Self {
        Self { api, cache }
    }

    pub fn built_in(cache: Option<PathBuf>) -> Self {
        Self::new(Some(Box::new(Http)), cache)
    }

    pub fn available(&self) -> bool {
        self.api.is_some()
    }

    /// 存在缓存里的；没有、读不出来或是旧格式时为 `None`。
    pub fn cached(&self) -> Option<Table> {
        let path = self.cache.as_ref()?.join(CACHE_FILE);
        serde_json::from_slice::<Table>(&std::fs::read(path).ok()?)
            .ok()
            .filter(|table| table.format == FORMAT)
    }

    /// 存下的 `season` 那一季的条目编号；没有、读不出来或是别的季时是空的。
    pub fn cached_subjects(&self, season: &str) -> Subjects {
        self.cache
            .as_ref()
            .and_then(|folder| std::fs::read(folder.join(SUBJECTS_FILE)).ok())
            .and_then(|bytes| serde_json::from_slice::<Subjects>(&bytes).ok())
            .filter(|subjects| subjects.season == season)
            .unwrap_or_else(|| Subjects {
                season: season.to_string(),
                found: BTreeMap::new(),
            })
    }

    /// 存下条目编号（只留一季，换季时盖掉）。写不进去就算了。
    pub fn save_subjects(&self, subjects: &Subjects) {
        if let Some(folder) = &self.cache {
            let _ = std::fs::create_dir_all(folder);
            if let Ok(bytes) = serde_json::to_vec(subjects) {
                let _ = std::fs::write(folder.join(SUBJECTS_FILE), bytes);
            }
        }
    }

    /// 取一份，记作 `now`（Unix 秒）时取到，存进缓存。会阻塞。
    pub fn download(&self, now: u64) -> Result<Table, String> {
        let api = self.api.as_ref().ok_or_else(|| "offline".to_string())?;
        let mut last = api.data();
        for _ in 1..ATTEMPTS {
            if last.is_ok() {
                break;
            }
            last = api.data();
        }
        let table = Table::read(&last?, now)?;
        if let Some(folder) = &self.cache {
            // 缓存写不进去不影响这次的结果。
            let _ = std::fs::create_dir_all(folder);
            if let Ok(bytes) = serde_json::to_vec(&table) {
                let _ = std::fs::write(folder.join(CACHE_FILE), bytes);
            }
        }
        Ok(table)
    }
}

#[cfg(test)]
pub(crate) mod tests {
    use super::*;
    use std::sync::Arc;
    use std::sync::atomic::{AtomicUsize, Ordering};

    /// 2026 年 11 月 16 日 00:00（UTC）。
    pub(crate) const NOW: u64 = 1_794_787_200;

    /// 假的 bangumi-data：前 `failures` 次失败，并数被调用了几次。
    #[derive(Default)]
    pub(crate) struct FakeApi {
        pub failures: usize,
        pub calls: Arc<AtomicUsize>,
    }

    impl Api for FakeApi {
        fn data(&self) -> Result<Vec<u8>, String> {
            if self.calls.fetch_add(1, Ordering::SeqCst) < self.failures {
                return Err("reset".into());
            }
            Ok(r#"{"items": [
                {"title": "月曜のアニメ", "titleTranslate": {"zh-Hans": ["周一的番"]},
                 "begin": "2026-10-05T14:00:00.000Z", "broadcast": "R/2026-10-05T15:30:00.000Z/P7D", "end": ""},
                {"title": "剣になりました", "titleTranslate": {"zh-Hans": ["成为魔剑 第二季"]},
                 "begin": "2026-10-07T15:00:00.000Z", "end": ""},
                {"title": "名前が違うアニメ", "titleTranslate": {"zh-Hans": ["完全不同的名字"]},
                 "begin": "2026-10-06T12:00:00.000Z", "broadcast": "R/2026-10-06T13:00:00.000Z/P7D", "end": "",
                 "sites": [{"site": "bangumi", "id": "634708"}, {"site": "anidb", "id": "19955"}]},
                {"title": "薬屋のひとりごと 第3期", "titleTranslate": {"zh-Hans": ["药屋少女的呢喃 第三季"]},
                 "begin": "2026-10-03T16:00:00.000Z", "end": "",
                 "sites": [{"site": "bangumi", "id": "500100"}, {"site": "anidb", "id": null}, {"site": "dmhy"}]},
                {"title": "归还者的魔法要特别 第二季", "begin": "2026-10-04T14:30:00.000Z", "end": ""},
                {"title": "播完的番", "begin": "2026-07-01T12:00:00.000Z", "end": "2026-09-30T12:00:00.000Z"},
                {"title": "很久以前开播", "begin": "1999-10-20T09:30:00.000Z", "end": ""},
                {"title": "没有时间", "begin": "", "end": ""}
            ]}"#
                .into())
        }
    }

    fn table() -> Table {
        Table::read(&FakeApi::default().data().unwrap(), NOW).unwrap()
    }

    #[test]
    fn shows_still_airing_are_found_by_name() {
        let table = table();
        let at = |title: &str| table.first_airing(0, None, title).map(|at| at.to_rfc3339());
        // 有每周的播出时间就用它，不用开播时间。
        assert_eq!(at("周一的番").as_deref(), Some("2026-10-05T15:30:00+00:00"));
        assert_eq!(at("月曜のアニメ"), at("周一的番"));
        // 标点空白不管，“第二期”和“第二季”算一样，开头一样也算。
        assert_eq!(
            at("成为魔剑  第二期").as_deref(),
            Some("2026-10-07T15:00:00+00:00")
        );
        assert!(at("周一的番 特别版").is_some());
        for missing in ["播完的番", "很久以前开播", "没有时间", "周一", "别的番"]
        {
            assert_eq!(at(missing), None, "{missing}");
        }
    }

    #[test]
    fn a_show_is_found_by_its_anidb_id() {
        let table = table();
        // 名字完全不一样，按 AniDB 编号（就是弹弹play 的作品编号）对上。
        let at = table
            .first_airing(19955, None, "冷淡的佐藤同学只对我撒娇")
            .map(|at| at.to_rfc3339());
        assert_eq!(at.as_deref(), Some("2026-10-06T13:00:00+00:00"));
        assert!(table.knows_anidb(19955));
        assert!(!table.knows_anidb(19444));
    }

    #[test]
    fn a_show_is_found_by_its_bangumi_subject() {
        let table = table();
        // bangumi-data 里这一部没有 AniDB 编号，名字也不一样（“续篇”和“第三季”），按 Bangumi 条目编号对上。
        let at = |subject| {
            table
                .first_airing(19444, subject, "药屋少女的呢喃 续篇")
                .map(|at| at.to_rfc3339())
        };
        assert_eq!(
            at(Some(500100)).as_deref(),
            Some("2026-10-03T16:00:00+00:00")
        );
        assert_eq!(at(None), None);
        assert_eq!(at(Some(1)), None);
    }

    #[test]
    fn season_numbers_written_differently_still_match() {
        let table = table();
        let at = |title: &str| table.first_airing(0, None, title).map(|at| at.to_rfc3339());
        assert_eq!(
            at("归还者的魔法要特别 第2季").as_deref(),
            Some("2026-10-04T14:30:00+00:00")
        );
        assert_eq!(
            at("归还者的魔法要特别 第２期"),
            at("归还者的魔法要特别 第2季")
        );
        assert_eq!(key("第十二季"), "第12季");
        assert_eq!(key("第十季"), "第10季");
        assert_eq!(key("二十三"), "23");
        // 不像数字的写法照原样留着。
        assert_eq!(key("一二"), "一二");
    }

    #[test]
    fn a_show_found_nowhere_has_no_time() {
        // 编号、名字都对不上：留在“未定”。
        assert_eq!(
            table().first_airing(20201, Some(999), "顾长歌：我！天命大反派"),
            None
        );
    }

    #[test]
    fn old_caches_and_other_seasons_are_not_used() {
        let folder =
            std::env::temp_dir().join(format!("nkuplay-airtimes-old-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&folder);
        std::fs::create_dir_all(&folder).unwrap();
        let source = Source::new(None, Some(folder.clone()));
        // 以前的格式没有编号：当作没有，重新取。
        std::fs::write(
            folder.join(CACHE_FILE),
            r#"{"fetched": 1794787200, "slots": [{"names": ["周1的番"], "begin": 1791214200}]}"#,
        )
        .unwrap();
        assert_eq!(source.cached(), None);
        // 条目编号按季存，换了季就是空的。
        let mut subjects = source.cached_subjects("202610");
        assert!(subjects.found.is_empty());
        subjects.found.insert(19444, 500100);
        subjects.found.insert(20201, 0);
        source.save_subjects(&subjects);
        let again = source.cached_subjects("202610");
        assert_eq!(again, subjects);
        assert_eq!(
            (again.of(19444), again.of(20201), again.of(1)),
            (Some(500100), None, None)
        );
        assert!(source.cached_subjects("202701").found.is_empty());
        let _ = std::fs::remove_dir_all(&folder);
    }

    #[test]
    fn a_download_is_tried_again_and_kept_in_the_cache() {
        let folder = std::env::temp_dir().join(format!("nkuplay-airtimes-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&folder);
        let api = FakeApi {
            failures: 2,
            ..FakeApi::default()
        };
        let calls = Arc::clone(&api.calls);
        let source = Source::new(Some(Box::new(api)), Some(folder.clone()));
        assert_eq!(source.cached(), None);
        let table = source.download(NOW).unwrap();
        assert_eq!(calls.load(Ordering::SeqCst), 3);
        assert_eq!(source.cached().as_ref(), Some(&table));
        assert!(table.fresh(NOW + 60) && !table.fresh(NOW + FRESH));
        let _ = std::fs::remove_dir_all(&folder);
    }

    #[test]
    fn a_failure_is_reported() {
        let api = FakeApi {
            failures: 9,
            ..FakeApi::default()
        };
        assert!(
            Source::new(Some(Box::new(api)), None)
                .download(NOW)
                .is_err()
        );
        assert!(Source::new(None, None).download(NOW).is_err());
    }
}
