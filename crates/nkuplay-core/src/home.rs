//! 首页：大卡轮播媒体库里的番（剧照、海报、开播日期、话数、简介），右边和下面是继续播放
//! （最近看的在前，每部番一条；看的时候写成“今天 20:00”“11月24日”），每条可以标记看完或从首页拿掉。

use crate::details;
use crate::{NkuplayEngine, unix_now};
use chrono::{DateTime, Datelike, FixedOffset, Utc};
use nkuplay_protocol::{CommandError, HeroDot, HomeShow, MediaSource, Series};
use std::path::PathBuf;

/// 找一部番的剧照时最多看前几集。
const STILL_EPISODES: u32 = 24;

/// 上次看的时候怎么写：同一天“今天 20:00”，前一天“昨天 00:27”，再早“11月24日”，不是今年的带年份。
pub(crate) fn when_text(at: DateTime<FixedOffset>, now: DateTime<FixedOffset>) -> String {
    let (day, today) = (at.date_naive(), now.date_naive());
    if day == today {
        format!("今天 {}", at.format("%H:%M"))
    } else if today.pred_opt() == Some(day) {
        format!("昨天 {}", at.format("%H:%M"))
    } else if day.year() == today.year() {
        format!("{}月{}日", day.month(), day.day())
    } else {
        format!("{}年{}月{}日", day.year(), day.month(), day.day())
    }
}

impl NkuplayEngine {
    /// Unix 秒 `at` 按本机时区写成 [`when_text`]；没记下（0）时为空。
    pub(crate) fn when_of(&self, at: u64) -> String {
        if at == 0 {
            return String::new();
        }
        let now = (self.today.clock)();
        let offset = *chrono::Local::now().offset();
        let Some(at) = DateTime::<Utc>::from_timestamp(at as i64, 0) else {
            return String::new();
        };
        when_text(at.with_timezone(&offset), now.with_timezone(&offset))
    }

    /// 大卡轮播的番：媒体库里的（不含隐藏的），按媒体库的排序。
    pub(crate) fn home_shows(&mut self) -> Vec<HomeShow> {
        let mut series: Vec<Series> = self.state.series.clone();
        self.sort_series(&mut series);
        series
            .into_iter()
            .enumerate()
            .map(|(index, series)| {
                let anime_id = self.anime_of_series(series.id);
                let info = anime_id
                    .and_then(|id| self.details_source.cached(id))
                    .and_then(|info| info.details);
                let still = anime_id.and_then(|id| self.series_still(id, series.episodes));
                HomeShow {
                    id: index as i64 + 1,
                    series_id: series.id,
                    title: series.title.clone(),
                    has_still: still.is_some(),
                    still: still.map_or_else(|| MediaSource::new(String::new()), MediaSource::file),
                    poster: series.poster.clone(),
                    has_poster: series.has_poster,
                    premiere: info
                        .as_ref()
                        .map(details::premiere_text)
                        .unwrap_or_default(),
                    episode_count: info
                        .as_ref()
                        .map_or(0, |info| details::episode_count(info) as i64),
                    kind: info
                        .as_ref()
                        .map(|info| info.type_description.clone())
                        .unwrap_or_default(),
                    summary: info.as_ref().map(details::summary).unwrap_or_default(),
                }
            })
            .collect()
    }

    /// 媒体库里编号为 `id` 的番是弹弹play 的哪部作品；没认出时为空。
    fn anime_of_series(&self, id: i64) -> Option<i64> {
        let item = usize::try_from(id - 1)
            .ok()
            .and_then(|at| self.shelf.get(at))?;
        item.key.strip_prefix("anime:")?.parse().ok()
    }

    /// 一部番的一张剧照，只看缓存：从第一集往后找，第一张有的。查过的记下。
    fn series_still(&mut self, anime_id: i64, episodes: i64) -> Option<PathBuf> {
        if let Some(known) = self.series_stills.get(&anime_id) {
            return known.clone();
        }
        let last = u32::try_from(episodes)
            .unwrap_or(1)
            .clamp(1, STILL_EPISODES);
        let found = self.tmdb_of(anime_id).and_then(|(tv, season)| {
            (1..=last)
                .find_map(|episode| self.stills.cached(tv, season, episode).into_iter().next())
        });
        self.series_stills.insert(anime_id, found.clone());
        found
    }

    /// 大卡还没有剧照的番：详情已经缓存过的，要第一集的一张剧照（`load_home` 在后台取）。
    pub(crate) fn wanted_series_stills(&mut self) -> Vec<(i64, u32, u32)> {
        let shows: Vec<(i64, i64)> = self
            .state
            .series
            .iter()
            .filter_map(|series| Some((self.anime_of_series(series.id)?, series.episodes)))
            .collect();
        let mut wanted = Vec::new();
        for (anime_id, episodes) in shows {
            if self.series_still(anime_id, episodes).is_none()
                && let Some((tv, season)) = self.tmdb_of(anime_id)
            {
                wanted.push((tv, season, 1));
            }
        }
        wanted
    }

    /// 把首页大卡放进界面状态；正在显示的那部不在了就换成第一部。
    pub(crate) fn publish_hero(&mut self) {
        let shows = self.home_shows();
        let at = self
            .hero_key
            .and_then(|key| shows.iter().position(|show| show.series_id == key))
            .unwrap_or(0);
        let shown = shows.get(at).cloned();
        self.hero_key = shown.as_ref().map(|show| show.series_id);
        self.state.hero_dots = shows
            .iter()
            .enumerate()
            .map(|(index, show)| HeroDot {
                id: show.id,
                on: index == at,
            })
            .collect();
        self.state.hero = shown.into_iter().collect();
        self.hero_shows = shows;
    }

    pub(crate) fn show_hero_at(&mut self, id: i64) {
        if let Some(show) = self.hero_shows.iter().find(|show| show.id == id) {
            self.hero_key = Some(show.series_id);
            self.publish_hero();
        }
    }

    pub(crate) fn step_hero_by(&mut self, step: i64) {
        let count = self.hero_shows.len() as i64;
        if count > 0 {
            let at = self.state.hero.first().map_or(0, |show| show.id - 1);
            self.show_hero_at(at.saturating_add(step).rem_euclid(count) + 1);
        }
    }

    /// 继续播放里编号为 `id` 的那一条的视频地址。
    fn recent_url(&self, id: i64) -> Result<String, CommandError> {
        self.state
            .recents
            .iter()
            .find(|recent| recent.id == id)
            .map(|recent| recent.source.url.clone())
            .ok_or_else(|| CommandError::new("unknown_recent", format!("there is no recent {id}")))
    }

    pub(crate) fn finish_recent_at(&mut self, id: i64) -> Result<(), CommandError> {
        let url = self.recent_url(id)?;
        self.library.finish(&url, unix_now());
        self.account_finished(std::slice::from_ref(&url));
        self.want_images(true);
        self.save_library();
        Ok(())
    }

    pub(crate) fn hide_recent_at(&mut self, id: i64) -> Result<(), CommandError> {
        let url = self.recent_url(id)?;
        self.library.hide_from_home(&url);
        self.save_library();
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use chrono::TimeZone;

    #[test]
    fn the_time_of_watching_reads_like_a_person_would_say_it() {
        let zone = FixedOffset::east_opt(8 * 3600).unwrap();
        let now = zone.with_ymd_and_hms(2026, 12, 5, 9, 30, 0).unwrap();
        let at = |m, d, h, min| zone.with_ymd_and_hms(2026, m, d, h, min, 0).unwrap();
        assert_eq!(when_text(at(12, 5, 8, 5), now), "今天 08:05");
        assert_eq!(when_text(at(12, 4, 0, 27), now), "昨天 00:27");
        assert_eq!(when_text(at(11, 24, 20, 0), now), "11月24日");
        let last_year = zone.with_ymd_and_hms(2025, 12, 31, 23, 0, 0).unwrap();
        assert_eq!(when_text(last_year, now), "2025年12月31日");
    }
}
