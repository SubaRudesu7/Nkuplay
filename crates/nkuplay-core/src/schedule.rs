//! 新番时间表：这一周里每部番那天播的是第几话、播了没有、还有几分钟。
//!
//! 星期按弹弹play（北京时间），几点和第一次播出的时刻按 bangumi-data，之后每周同一时刻播一集。

use chrono::{DateTime, Duration, FixedOffset, NaiveDate, Utc};

/// 北京时间。弹弹play 的星期按它算。
pub(crate) fn beijing() -> FixedOffset {
    FixedOffset::east_opt(8 * 60 * 60).expect("东八区")
}

/// 一部番在某一天播的那一集。
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct Slot {
    /// 第几话；那天还没开播时为 0。
    pub episode: i64,
    /// 到 `now` 已经播了。
    pub aired: bool,
    /// 还有几分钟播（不足一分钟算一分钟）；播了的为 -1。
    pub minutes_left: i64,
}

/// 第一次播出在 `first` 的番，在 `date`（北京时间的日期）这一天播的那一集。
///
/// 弹弹play 的星期和 bangumi-data 的时刻偶尔差一天，所以周数四舍五入。
pub(crate) fn slot(first: DateTime<Utc>, date: NaiveDate, now: DateTime<Utc>) -> Slot {
    let local = first.with_timezone(&beijing());
    let moment = date
        .and_time(local.time())
        .and_local_timezone(beijing())
        .single()
        .map_or(first, |at| at.with_timezone(&Utc));
    let week = Duration::days(7).num_minutes() as f64;
    let weeks = ((moment - first).num_minutes() as f64 / week).round() as i64;
    let aired = moment <= now;
    let left = (moment - now).num_seconds();
    Slot {
        episode: if weeks >= 0 { weeks + 1 } else { 0 },
        aired,
        minutes_left: if aired { -1 } else { (left + 59) / 60 },
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use chrono::TimeZone;

    fn at(y: i32, m: u32, d: u32, h: u32, min: u32) -> DateTime<Utc> {
        beijing()
            .with_ymd_and_hms(y, m, d, h, min, 0)
            .unwrap()
            .with_timezone(&Utc)
    }

    fn day(y: i32, m: u32, d: u32) -> NaiveDate {
        NaiveDate::from_ymd_opt(y, m, d).unwrap()
    }

    #[test]
    fn the_episode_counts_the_weeks_since_the_first_airing() {
        // 10 月 2 日（周五）22:30 开播，12 月 4 日是第 10 话。
        let first = at(2026, 10, 2, 22, 30);
        let now = at(2026, 12, 4, 21, 40);
        let slot = slot(first, day(2026, 12, 4), now);
        assert_eq!(
            slot,
            Slot {
                episode: 10,
                aired: false,
                minutes_left: 50
            }
        );
    }

    #[test]
    fn an_airing_that_has_passed_is_aired() {
        let first = at(2026, 10, 9, 0, 28);
        let now = at(2026, 12, 4, 21, 40);
        let slot = slot(first, day(2026, 12, 4), now);
        assert_eq!(
            slot,
            Slot {
                episode: 9,
                aired: true,
                minutes_left: -1
            }
        );
    }

    #[test]
    fn a_day_off_by_one_still_counts_the_same_week() {
        // bangumi-data 是周四 23:30，弹弹play 记在周五。
        let first = at(2026, 10, 1, 23, 30);
        let slot = slot(first, day(2026, 10, 9), at(2026, 10, 1, 0, 0));
        assert_eq!(slot.episode, 2);
    }

    #[test]
    fn before_the_first_airing_there_is_no_episode() {
        let first = at(2026, 12, 11, 22, 0);
        let slot = slot(first, day(2026, 12, 4), at(2026, 12, 4, 12, 0));
        assert_eq!(slot.episode, 0);
        assert!(!slot.aired);
        assert_eq!(slot.minutes_left, 600);
    }
}
