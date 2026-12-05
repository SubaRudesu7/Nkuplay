//! API 应答里用到的字段（按 `api.bgm.tv/v0` 的 OpenAPI 定义），只取引擎用得到的。

use serde::{Deserialize, Deserializer, Serialize};

/// 登录的用户（`GET /v0/me`）。
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct User {
    pub id: i64,
    /// 用户名（可能是数字编号），读收藏时用它。
    #[serde(default, deserialize_with = "null_as_default")]
    pub username: String,
    #[serde(default, deserialize_with = "null_as_default")]
    pub nickname: String,
    #[serde(default)]
    pub avatar: Images,
}

/// 一组不同大小的图片地址；没有的为空。
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct Images {
    #[serde(default, deserialize_with = "null_as_default")]
    pub large: String,
    #[serde(default, deserialize_with = "null_as_default")]
    pub common: String,
    #[serde(default, deserialize_with = "null_as_default")]
    pub medium: String,
    #[serde(default, deserialize_with = "null_as_default")]
    pub small: String,
}

impl Images {
    /// 适合小图（头像、列表里的海报）的那张：medium，没有就退到别的。
    pub fn medium_or_any(&self) -> &str {
        [&self.medium, &self.common, &self.large, &self.small]
            .into_iter()
            .find(|url| !url.is_empty())
            .map_or("", |url| url.as_str())
    }
}

/// 收藏的类型。
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum CollectionType {
    Wish,
    Done,
    Doing,
    OnHold,
    Dropped,
}

impl CollectionType {
    pub fn code(self) -> i64 {
        match self {
            CollectionType::Wish => 1,
            CollectionType::Done => 2,
            CollectionType::Doing => 3,
            CollectionType::OnHold => 4,
            CollectionType::Dropped => 5,
        }
    }

    pub fn of(code: i64) -> Option<Self> {
        Some(match code {
            1 => CollectionType::Wish,
            2 => CollectionType::Done,
            3 => CollectionType::Doing,
            4 => CollectionType::OnHold,
            5 => CollectionType::Dropped,
            _ => return None,
        })
    }
}

/// 收藏里条目的简要信息（`SlimSubject`）。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct SlimSubject {
    pub id: i64,
    #[serde(default, deserialize_with = "null_as_default")]
    pub name: String,
    #[serde(default, deserialize_with = "null_as_default")]
    pub name_cn: String,
    #[serde(default)]
    pub images: Images,
    /// 一共几话；不知道时是 0。
    #[serde(default)]
    pub eps: i64,
}

impl SlimSubject {
    /// 中文名，没有就用原名。
    pub fn title(&self) -> &str {
        if self.name_cn.is_empty() {
            &self.name
        } else {
            &self.name_cn
        }
    }
}

/// 用户对一个条目的收藏（`UserSubjectCollection`）。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct Collection {
    pub subject_id: i64,
    /// 收藏类型的编号，见 [`CollectionType`]。
    #[serde(rename = "type")]
    pub kind: i64,
    /// 看到第几话（看过的正片数）。
    #[serde(default)]
    pub ep_status: i64,
    /// 最后改动的时间，例如 `2026-12-05T20:05:00+08:00`。
    #[serde(default, deserialize_with = "null_as_default")]
    pub updated_at: String,
    #[serde(default)]
    pub subject: Option<SlimSubject>,
}

impl Collection {
    pub fn collection_type(&self) -> Option<CollectionType> {
        CollectionType::of(self.kind)
    }
}

/// 条目的一集（`Episode`）。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct Episode {
    pub id: i64,
    /// 0 正片，1 SP，2 OP，3 ED。
    #[serde(rename = "type", default)]
    pub kind: i64,
    /// 在整个系列里排第几（续作可能接着上一季数）。
    #[serde(default)]
    pub sort: f64,
    /// 在这个条目里是第几话；有的条目没有。
    #[serde(default)]
    pub ep: Option<f64>,
}

impl Episode {
    /// 在这个条目里是第几话：有 `ep` 用 `ep`，没有用 `sort`。不是整数的（例如 12.5）不算。
    pub fn number(&self) -> Option<u32> {
        let number = self.ep.filter(|ep| *ep > 0.0).unwrap_or(self.sort);
        (number >= 1.0 && number.fract() == 0.0 && number <= f64::from(u32::MAX))
            .then_some(number as u32)
    }
}

/// 用户对一集的收藏（`UserEpisodeCollection`）。
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct EpisodeCollection {
    pub episode: Episode,
    /// 0 没标，1 想看，2 看过，3 抛弃。
    #[serde(rename = "type", default)]
    pub kind: i64,
}

impl EpisodeCollection {
    pub fn watched(&self) -> bool {
        self.kind == 2
    }
}

/// 分页的应答。
#[derive(Deserialize)]
pub(crate) struct Paged<T> {
    #[serde(default = "Vec::new")]
    pub data: Vec<T>,
    #[serde(default)]
    pub total: i64,
}

/// 资料站链接（例如弹弹play 给的 `https://bangumi.tv/subject/495291`）里的条目编号。
pub fn subject_id_of(url: &str) -> Option<i64> {
    let lower = url.to_ascii_lowercase();
    let known = ["bangumi.tv/", "bgm.tv/", "chii.in/"]
        .iter()
        .any(|host| lower.contains(host));
    if !known {
        return None;
    }
    let (_, rest) = lower.split_once("/subject/")?;
    let digits: String = rest.chars().take_while(char::is_ascii_digit).collect();
    digits.parse().ok().filter(|id| *id > 0)
}

/// `null` 当成默认值读。
fn null_as_default<'de, D, T>(deserializer: D) -> Result<T, D::Error>
where
    D: Deserializer<'de>,
    T: Default + Deserialize<'de>,
{
    Ok(Option::<T>::deserialize(deserializer)?.unwrap_or_default())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_subject_link_gives_its_id() {
        assert_eq!(
            subject_id_of("https://bangumi.tv/subject/495291"),
            Some(495291)
        );
        assert_eq!(subject_id_of("https://bgm.tv/subject/12?x=1"), Some(12));
        assert_eq!(subject_id_of("https://anidb.net/anime/18643"), None);
        assert_eq!(subject_id_of("https://bangumi.tv/person/3"), None);
    }

    #[test]
    fn a_collection_page_is_read() {
        let page: Paged<Collection> = serde_json::from_str(
            r#"{"data":[{"updated_at":"2026-12-05T20:05:00+08:00","comment":null,"tags":[],
                "subject":{"id":495291,"type":2,"name":"さよならララ","name_cn":"再见，拉拉",
                  "images":{"large":"l","common":"c","medium":"m","small":"s","grid":"g"},
                  "eps":12,"score":7.1},
                "subject_id":495291,"vol_status":0,"ep_status":11,"subject_type":2,"type":3,
                "rate":0,"private":false}],
              "total":1,"limit":30,"offset":0}"#,
        )
        .unwrap();
        assert_eq!(page.total, 1);
        let first = &page.data[0];
        assert_eq!(first.collection_type(), Some(CollectionType::Doing));
        assert_eq!(first.ep_status, 11);
        let subject = first.subject.as_ref().unwrap();
        assert_eq!((subject.title(), subject.eps), ("再见，拉拉", 12));
        assert_eq!(subject.images.medium_or_any(), "m");
    }

    #[test]
    fn episodes_are_numbered_inside_their_subject() {
        let page: Paged<Episode> = serde_json::from_str(
            r#"{"data":[{"id":1,"type":0,"sort":13,"ep":1,"name":"a"},
                        {"id":2,"type":0,"sort":2,"ep":null},
                        {"id":3,"type":0,"sort":12.5,"ep":0}],"total":3}"#,
        )
        .unwrap();
        let numbers: Vec<_> = page.data.iter().map(Episode::number).collect();
        assert_eq!(numbers, [Some(1), Some(2), None]);
    }

    #[test]
    fn the_user_is_read() {
        let user: User = serde_json::from_str(
            r#"{"avatar":{"large":"L","medium":"M","small":"S"},"sign":"","username":"sai",
                "nickname":"Sai","id":1,"user_group":10}"#,
        )
        .unwrap();
        assert_eq!(user.nickname, "Sai");
        assert_eq!(user.avatar.medium_or_any(), "M");
    }
}
