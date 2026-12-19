//! 首页推荐（2026-12-19 用户定）：只从本季新番里挑，按“评分 × 口味”加权随机抽；卡上不写理由。
//!
//! - 候选：本季新番里有评分的，去掉媒体库（含隐藏的）和继续观看里已经有的；6 分以上的不够时按评分往下补。
//!   续作（名字里有“第二季”“续篇”之类）只在前作在媒体库里时才推，这时排在最前；前作不在的不推。
//! - 口味：媒体库里番的标签合在一起，看过的分量更重；“TV”“日本”、年份这些不算，很多番都有的标签降权。
//!   分数 = 评分 ×（1 + 和口味有多像，0 到 1）；媒体库是空的时就是评分。
//! - 抽：分数最高的 12 部里按分数加权随机抽。同一个种子抽出来的一样，所以一次启动里不变。

use nkuplay_dandanplay::BangumiDetails;
use regex::Regex;
use std::collections::{HashMap, HashSet};
use std::sync::LazyLock;

/// 评分到这么多才推；不够填满时按评分往下补。
pub const MIN_RATING: f64 = 6.0;
/// 从分数最高的这么多部里抽。
const POOL: usize = 12;

/// 名字里表示续作的写法：第二季、第3期、第十一季、续篇、完结季、最终季、Season 2、2nd Season、act2、S2、Ⅱ、
/// 末尾的“ 2”……（“第一季”不算）。
static SEQUEL: LazyLock<Regex> = LazyLock::new(|| {
    Regex::new(concat!(
        r"第\s*(?:[一二三四五六七八九十]{2,}|[二三四五六七八九十]|[2-9]|\d{2,})\s*[季期部章]",
        r"|续篇|续集|续章|完结篇|完结季|最终季|最终章|后篇",
        r"|(?i:season)\s*[2-9]|[2-9](?i:nd|rd|th)\s*(?i:season)|\b(?i:act)\s*[2-9]|\bS[2-9]\b",
        r"|[ⅡⅢⅣⅤ]|\b(?:II|III|IV)\b|\s[2-9]$",
    ))
    .expect("续作的写法")
});

/// 类别、地区这些标签说明不了口味（年份和季度另外去掉）。
const PLAIN_TAGS: &[&str] = &[
    "TV",
    "WEB",
    "OVA",
    "OAD",
    "剧场版",
    "电影",
    "日本",
    "中国",
    "日本动画",
];

/// 本季新番里的一部。
pub struct Candidate<'a> {
    /// 弹弹play 的作品编号。
    pub id: i64,
    pub title: &'a str,
    /// 综合评分，0 到 10；没人评时为 0。
    pub rating: f64,
    /// 缓存里的详情（标签、关联作品）；还没有时为空。
    pub details: Option<&'a BangumiDetails>,
}

/// 用户已经有的番。
#[derive(Default)]
pub struct Owned<'a> {
    /// 媒体库（含隐藏的）和继续观看里认出的作品编号。
    pub ids: HashSet<i64>,
    /// 这些番的名字，认续作的前作用。
    pub titles: Vec<String>,
    /// 口味：有详情的番和它的分量（看过的重）。
    pub tastes: Vec<(&'a BangumiDetails, f64)>,
}

/// 名字看着是续作。
pub fn is_sequel(title: &str) -> bool {
    SEQUEL.is_match(title)
}

/// 挑出最多 `count` 部，按显示的先后给出作品编号：前作在媒体库里的续作在最前（按分数），
/// 其余从分数最高的几部里按分数加权随机抽。`seed` 一样，结果就一样。
pub fn pick(candidates: &[Candidate], owned: &Owned, seed: u64, count: usize) -> Vec<i64> {
    let owned_bases: HashSet<String> = owned
        .titles
        .iter()
        .map(|title| base_title(title))
        .filter(|base| !base.is_empty())
        .collect();
    let mut follow_ups = Vec::new();
    let mut fresh = Vec::new();
    for candidate in candidates
        .iter()
        .filter(|candidate| candidate.rating > 0.0 && !owned.ids.contains(&candidate.id))
    {
        if !is_sequel(candidate.title) {
            fresh.push(candidate);
        } else if continues(candidate, owned, &owned_bases) {
            follow_ups.push(candidate);
        }
    }
    let taste = Taste::new(owned, candidates);
    let score =
        |candidate: &Candidate| candidate.rating * (1.0 + taste.similarity(candidate.details));

    follow_ups.sort_by(|a, b| score(b).total_cmp(&score(a)));
    let mut picked: Vec<i64> = follow_ups
        .iter()
        .map(|candidate| candidate.id)
        .take(count)
        .collect();

    // 6 分以上的都进来；不够填满时按评分往下补。
    fresh.sort_by(|a, b| b.rating.total_cmp(&a.rating));
    let need = count - picked.len();
    let above = fresh
        .iter()
        .filter(|candidate| candidate.rating >= MIN_RATING)
        .count();
    let mut pool: Vec<(i64, f64)> = fresh
        .iter()
        .take(above.max(need))
        .map(|candidate| (candidate.id, score(candidate)))
        .collect();
    pool.sort_by(|a, b| b.1.total_cmp(&a.1));
    pool.truncate(POOL.max(need));

    let mut random = Random(seed);
    while picked.len() < count && !pool.is_empty() {
        let total: f64 = pool.iter().map(|(_, score)| score * score).sum();
        let mut left = random.unit() * total;
        let at = pool
            .iter()
            .position(|(_, score)| {
                left -= score * score;
                left < 0.0
            })
            .unwrap_or(pool.len() - 1);
        picked.push(pool.remove(at).0);
    }
    picked
}

/// 续作的前作在媒体库里：详情里的关联作品有媒体库里的，或者去掉续作写法的名字和媒体库里某部的一样。
fn continues(candidate: &Candidate, owned: &Owned, owned_bases: &HashSet<String>) -> bool {
    let related = candidate.details.is_some_and(|details| {
        details
            .relateds
            .iter()
            .any(|related| owned.ids.contains(&related.anime_id))
    });
    related || owned_bases.contains(&base_title(candidate.title))
}

/// 去掉续作写法以后的名字，只留字母和数字、转成小写：“药屋少女的呢喃 续篇”和“药屋少女的呢喃”一样。
fn base_title(title: &str) -> String {
    let cut = SEQUEL
        .find(title)
        .map_or(title, |found| &title[..found.start()]);
    normalized(cut)
}

/// 只留字母和数字、转成小写（`Re：从零` 和 `Re:从零` 一样）。
fn normalized(text: &str) -> String {
    text.chars()
        .filter(|c| c.is_alphanumeric())
        .flat_map(char::to_lowercase)
        .collect()
}

/// 一部番的标签：名字（[`normalized`]）到分量（打这个标签的人数 / 这部番人数最多的那个标签的）。
/// [`PLAIN_TAGS`]、年份和季度（`2026`、`2026年10月`）不算。
fn tags_of(details: &BangumiDetails) -> HashMap<String, f64> {
    let kept: Vec<(&str, i64)> = details
        .tags
        .iter()
        .map(|tag| (tag.name.trim(), tag.count))
        .filter(|(name, count)| {
            let dated = name.chars().any(|c| c.is_ascii_digit())
                && name
                    .chars()
                    .all(|c| c.is_ascii_digit() || "年月季".contains(c));
            *count > 0 && !name.is_empty() && !dated && !PLAIN_TAGS.contains(name)
        })
        .collect();
    let most = kept.iter().map(|(_, count)| *count).max().unwrap_or(0);
    let mut tags = HashMap::new();
    for (name, count) in kept {
        let share = count as f64 / most as f64;
        let entry = tags.entry(normalized(name)).or_insert(0.0);
        *entry = f64::max(*entry, share);
    }
    tags
}

/// 口味：媒体库里番的标签合在一起（乘上各自的分量），每个标签按有它的番的多少降权。
struct Taste {
    /// 标签到降权以后的分量。
    profile: HashMap<String, f64>,
    /// 每个标签的降权系数：ln((一共几部 + 1) / (有这个标签的几部 + 1))，番番都有的接近 0。
    idf: HashMap<String, f64>,
    /// `profile` 的长度（余弦相似度用）。
    norm: f64,
}

impl Taste {
    /// 降权按媒体库里的番和本季新番一起数。
    fn new(owned: &Owned, candidates: &[Candidate]) -> Self {
        let documents: Vec<HashMap<String, f64>> = owned
            .tastes
            .iter()
            .map(|(details, _)| tags_of(details))
            .chain(
                candidates
                    .iter()
                    .filter_map(|candidate| candidate.details)
                    .map(tags_of),
            )
            .collect();
        let mut having: HashMap<&str, usize> = HashMap::new();
        for tag in documents.iter().flat_map(HashMap::keys) {
            *having.entry(tag.as_str()).or_default() += 1;
        }
        let total = documents.len() as f64;
        let idf: HashMap<String, f64> = having
            .into_iter()
            .map(|(tag, count)| (tag.to_string(), ((total + 1.0) / (count as f64 + 1.0)).ln()))
            .collect();
        let mut profile: HashMap<String, f64> = HashMap::new();
        for (details, weight) in &owned.tastes {
            for (tag, share) in tags_of(details) {
                let lowered = share * idf.get(&tag).copied().unwrap_or(0.0);
                *profile.entry(tag).or_default() += weight * lowered;
            }
        }
        let norm = profile
            .values()
            .map(|value| value * value)
            .sum::<f64>()
            .sqrt();
        Self { profile, idf, norm }
    }

    /// 一部番和口味有多像，0 到 1（余弦相似度）；没有口味或没有详情时为 0。
    fn similarity(&self, details: Option<&BangumiDetails>) -> f64 {
        let Some(details) = details else {
            return 0.0;
        };
        if self.norm == 0.0 {
            return 0.0;
        }
        let vector: Vec<(String, f64)> = tags_of(details)
            .into_iter()
            .map(|(tag, share)| {
                let lowered = share * self.idf.get(&tag).copied().unwrap_or(0.0);
                (tag, lowered)
            })
            .collect();
        let norm = vector
            .iter()
            .map(|(_, value)| value * value)
            .sum::<f64>()
            .sqrt();
        if norm == 0.0 {
            return 0.0;
        }
        let dot: f64 = vector
            .iter()
            .map(|(tag, value)| value * self.profile.get(tag).copied().unwrap_or(0.0))
            .sum();
        (dot / (norm * self.norm)).clamp(0.0, 1.0)
    }
}

/// SplitMix64：种子一样，出来的一串数就一样。
struct Random(u64);

impl Random {
    /// 0 到 1 之间（不含 1）的一个数。
    fn unit(&mut self) -> f64 {
        self.0 = self.0.wrapping_add(0x9E37_79B9_7F4A_7C15);
        let mut z = self.0;
        z = (z ^ (z >> 30)).wrapping_mul(0xBF58_476D_1CE4_E5B9);
        z = (z ^ (z >> 27)).wrapping_mul(0x94D0_49BB_1331_11EB);
        z ^= z >> 31;
        (z >> 11) as f64 / (1u64 << 53) as f64
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::details::tests::named;
    use crate::shin::tests::rated;

    fn candidate<'a>(
        id: i64,
        title: &'a str,
        rating: f64,
        details: Option<&'a BangumiDetails>,
    ) -> Candidate<'a> {
        Candidate {
            id,
            title,
            rating,
            details,
        }
    }

    #[test]
    fn sequels_are_told_by_their_names() {
        for title in [
            "黑色五叶草 第二季",
            "药屋少女的呢喃 续篇",
            "一念永恒 完结季",
            "乱马1/2 第三季",
            "Re：从零开始的异世界生活 第四季",
            "钻石王牌 act2 第二季",
            "诛仙 最终季",
            "某部番 第十一季",
            "Overlord Season 2",
            "Vinland Saga 2nd Season",
            "无职转生 II",
            "某部番 S2",
            "某部番 2",
        ] {
            assert!(is_sequel(title), "{title}");
        }
        for title in [
            "灵境行者",
            "乱马1/2",
            "BanG Dream! YUME∞MITA",
            "学生会也有洞！",
            "某部番 第一季",
            "86",
            "Ai",
        ] {
            assert!(!is_sequel(title), "{title}");
        }
        assert_eq!(
            base_title("药屋少女的呢喃 续篇"),
            base_title("药屋少女的呢喃")
        );
        assert_eq!(
            base_title("Re：从零开始的异世界生活 第四季"),
            base_title("Re:从零开始的异世界生活 第三季")
        );
    }

    #[test]
    fn a_sequel_comes_first_when_its_first_season_is_owned_and_is_left_out_otherwise() {
        let candidates = [
            candidate(1, "药屋少女的呢喃 续篇", 8.1, None),
            candidate(2, "黑色五叶草 第二季", 7.6, None),
            candidate(3, "灵境行者", 8.2, None),
            candidate(4, "择日飞升", 7.7, None),
        ];
        let owned = Owned {
            titles: vec!["药屋少女的呢喃".into()],
            ..Owned::default()
        };
        for seed in 0..20 {
            let picked = pick(&candidates, &owned, seed, 3);
            assert_eq!(picked[0], 1);
            assert!(!picked.contains(&2));
            assert_eq!(picked.len(), 3);
        }
        // 名字对不上，但详情的关联作品里有媒体库里的番，也算前作在。
        let mut details = named(2, "黑色五叶草 第二季", &[]);
        details.relateds = vec![rated(77, "黑色五叶草", 7.0)];
        let candidates = [candidate(2, "黑色五叶草 第二季", 7.6, Some(&details))];
        let owned = Owned {
            ids: HashSet::from([77]),
            ..Owned::default()
        };
        assert_eq!(pick(&candidates, &owned, 1, 3), [2]);
    }

    #[test]
    fn owned_and_unrated_anime_are_left_out() {
        let candidates = [
            candidate(1, "已经有的", 8.0, None),
            candidate(2, "没人评的", 0.0, None),
            candidate(3, "新的", 6.5, None),
        ];
        let owned = Owned {
            ids: HashSet::from([1]),
            ..Owned::default()
        };
        assert_eq!(pick(&candidates, &owned, 7, 3), [3]);
    }

    #[test]
    fn anime_below_six_fill_in_only_when_needed() {
        let candidates = [
            candidate(1, "七分", 7.0, None),
            candidate(2, "六分半", 6.5, None),
            candidate(3, "五分半", 5.5, None),
            candidate(4, "五分", 5.0, None),
        ];
        let owned = Owned::default();
        let sorted = |mut ids: Vec<i64>| {
            ids.sort();
            ids
        };
        assert_eq!(sorted(pick(&candidates, &owned, 3, 2)), [1, 2]);
        assert_eq!(sorted(pick(&candidates, &owned, 3, 3)), [1, 2, 3]);
    }

    #[test]
    fn anime_like_the_library_score_higher() {
        let yuri = named(
            10,
            "百合番",
            &[
                ("百合", 900),
                ("日常", 600),
                ("TV", 1000),
                ("2026年7月", 800),
            ],
        );
        let liked = named(
            1,
            "也是百合",
            &[
                ("百合", 500),
                ("日常", 300),
                ("TV", 600),
                ("2026年10月", 700),
            ],
        );
        let other = named(
            2,
            "异世界番",
            &[
                ("异世界", 500),
                ("后宫", 300),
                ("TV", 600),
                ("2026年10月", 700),
            ],
        );
        let owned = Owned {
            tastes: vec![(&yuri, 2.0)],
            ..Owned::default()
        };
        let candidates = [
            candidate(1, "也是百合", 7.0, Some(&liked)),
            candidate(2, "异世界番", 7.0, Some(&other)),
        ];
        let taste = Taste::new(&owned, &candidates);
        assert!(taste.similarity(Some(&liked)) > 0.9);
        // 只有“TV”和年份对得上的不算像。
        assert_eq!(taste.similarity(Some(&other)), 0.0);
        // 评分一样时，像的那部先被抽到的时候多得多。
        let first = (0..200)
            .filter(|seed| pick(&candidates, &owned, *seed, 1) == [1])
            .count();
        assert!(first > 130, "{first}");
        // 媒体库是空的：只看评分。
        let none = Taste::new(&Owned::default(), &candidates);
        assert_eq!(none.similarity(Some(&liked)), 0.0);
    }

    #[test]
    fn the_same_seed_picks_the_same_and_other_seeds_pick_others() {
        let names = [
            "番甲", "番乙", "番丙", "番丁", "番戊", "番己", "番庚", "番辛", "番壬", "番癸",
        ];
        let candidates: Vec<Candidate> = names
            .iter()
            .enumerate()
            .map(|(at, name)| candidate(at as i64 + 1, name, 6.0 + at as f64 * 0.2, None))
            .collect();
        let owned = Owned::default();
        assert_eq!(
            pick(&candidates, &owned, 42, 6),
            pick(&candidates, &owned, 42, 6)
        );
        let picked = pick(&candidates, &owned, 5, 6);
        assert_eq!(picked.iter().collect::<HashSet<_>>().len(), 6);
        let firsts: HashSet<i64> = (0..30)
            .map(|seed| pick(&candidates, &owned, seed, 6)[0])
            .collect();
        assert!(firsts.len() > 3, "{firsts:?}");
    }
}
