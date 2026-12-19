//! 首页：大卡轮播本季新番的推荐（怎么挑见 [`crate::recommend`]），右边两张卡和下面是继续播放
//! （最近看的在前，每部番一条；看的时候写成“今天 20:00”“11月24日”），每条可以标记看完或从首页拿掉。
//! 继续播放不够两部时，右边空着的卡也放推荐。

use crate::recommend::{self, Candidate, Owned};
use crate::shin::{Entry, Season};
use crate::{Arrival, NkuplayEngine, details, library_page, poster, unix_now};
use chrono::{DateTime, Datelike, FixedOffset, Utc};
use nkuplay_dandanplay::BangumiDetails;
use nkuplay_protocol::{CommandError, HeroDot, HomeShow, MediaSource};
use std::collections::{HashMap, HashSet};
use std::path::PathBuf;
use std::sync::Arc;

/// 大卡轮播几部推荐。
const HERO_PICKS: usize = 6;
/// 右边两张卡最多放几部推荐。
const SIDE_PICKS: usize = 2;
/// 挑推荐前，最多为几部本季新番取详情（按评分从高到低）。
const CANDIDATE_DETAILS: usize = 30;
/// 口味最多看媒体库里的几部番（继续观看里的在前）。
const TASTE_LIMIT: usize = 30;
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

/// 海报墙的合并键 `anime:<编号>` 里的作品编号；没认出的番（按名字合并的）为空。
fn anime_of_key(key: &str) -> Option<i64> {
    key.strip_prefix("anime:")?.parse().ok()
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

    /// 该挑推荐了就挑：首页出现过、有新番列表、还没挑过。先用缓存里有的挑出来放上去，不等详情
    /// （用户 12-19：没抓到东西时不要空白；没有剧照的卡是虚化的海报）。要看的详情（评分最高的本季新番、
    /// 口味要用的媒体库里的番）没缓存的，再在后台取一遍（只取详情）；取到了补上资料和剧照，挑中的不变，
    /// 下次启动挑的时候口味就全了。
    pub(crate) fn want_picks(&mut self) {
        if !self.home_loaded || self.season.is_none() || self.picks.is_some() {
            return;
        }
        self.choose_picks();
        if self.picks_loading || !self.details_source.available() {
            return;
        }
        let missing: Vec<i64> = self
            .pick_wanted()
            .into_iter()
            .filter(|id| self.details_source.cached(*id).is_none())
            .collect();
        if missing.is_empty() {
            return;
        }
        self.picks_loading = true;
        let source = Arc::clone(&self.details_source);
        self.in_background(move || {
            // 取不到的不管，当作没有详情。
            for id in missing {
                let _ = source.prefetch(id);
            }
            Arrival::PickDetails
        });
    }

    /// 挑推荐要看详情的作品：本季新番里评分最高的几部（已经有的除外），和口味要用的媒体库里的番。
    fn pick_wanted(&self) -> Vec<i64> {
        let owned = self.owned_ids();
        let mut rated: Vec<&Entry> = self
            .season
            .iter()
            .flat_map(|season| &season.anime)
            .filter(|anime| anime.rating > 0.0 && !owned.contains(&anime.id))
            .collect();
        rated.sort_by(|a, b| b.rating.total_cmp(&a.rating));
        rated
            .into_iter()
            .take(CANDIDATE_DETAILS)
            .map(|anime| anime.id)
            .chain(self.taste_ids().into_iter().map(|(id, _)| id))
            .collect()
    }

    /// 用户已经有的番的作品编号：媒体库（含隐藏的）和继续观看里认出的。
    fn owned_ids(&self) -> HashSet<i64> {
        self.shelf
            .iter()
            .chain(&self.hidden_shelf)
            .filter_map(|item| anime_of_key(&item.key))
            .chain(
                self.library
                    .watching()
                    .into_iter()
                    .filter_map(|recent| self.library.anime_of(recent)),
            )
            .collect()
    }

    /// 口味要看的番和分量：继续观看里的（看过，分量 2）在前，再是媒体库里的（看过的 2、没看过的 1），
    /// 最多 [`TASTE_LIMIT`] 部。
    fn taste_ids(&self) -> Vec<(i64, f64)> {
        let mut seen = HashSet::new();
        let watching = self
            .library
            .watching()
            .into_iter()
            .filter_map(|recent| self.library.anime_of(recent))
            .map(|id| (id, 2.0));
        let shelf = self
            .shelf
            .iter()
            .chain(&self.hidden_shelf)
            .filter_map(|item| {
                let id = anime_of_key(&item.key)?;
                let watched = library_page::watch_of(item, &self.library.progress).up_to > 0;
                Some((id, if watched { 2.0 } else { 1.0 }))
            });
        watching
            .chain(shelf)
            .filter(|(id, _)| seen.insert(*id))
            .take(TASTE_LIMIT)
            .collect()
    }

    /// 挑推荐（只看缓存里的详情），放进界面状态，再在后台为挑中的取剧照。
    pub(crate) fn choose_picks(&mut self) {
        let Some(season) = &self.season else {
            return;
        };
        let picks = self.picks_from(season);
        self.picks = Some(picks);
        self.pick_cards.clear();
        self.want_pick_stills();
        self.publish_hero();
    }

    fn picks_from(&self, season: &Season) -> Vec<i64> {
        // 列表里一部都没有评分（以前的缓存，重新取又还没取到）：当作分数一样来挑，不让首页空着；
        // 带评分的列表到了会重挑（见 `take_season`）。
        let unrated = season.unrated();
        let infos: HashMap<i64, BangumiDetails> = season
            .anime
            .iter()
            .filter(|anime| unrated || anime.rating > 0.0)
            .filter_map(|anime| Some((anime.id, self.details_source.cached(anime.id)?.details?)))
            .collect();
        let tastes: Vec<(BangumiDetails, f64)> = self
            .taste_ids()
            .into_iter()
            .filter_map(|(id, weight)| Some((self.details_source.cached(id)?.details?, weight)))
            .collect();
        let titles = self
            .shelf
            .iter()
            .chain(&self.hidden_shelf)
            .map(|item| item.title.clone())
            .chain(
                self.library
                    .watching()
                    .into_iter()
                    .map(|recent| recent.title.clone()),
            )
            .collect();
        let owned = Owned {
            ids: self.owned_ids(),
            titles,
            tastes: tastes
                .iter()
                .map(|(details, weight)| (details, *weight))
                .collect(),
        };
        let candidates: Vec<Candidate> = season
            .anime
            .iter()
            .map(|anime| Candidate {
                id: anime.id,
                title: &anime.title,
                rating: if unrated {
                    recommend::MIN_RATING
                } else {
                    anime.rating
                },
                details: infos.get(&anime.id),
            })
            .collect();
        recommend::pick(&candidates, &owned, self.seed, HERO_PICKS + SIDE_PICKS)
    }

    /// 挑中的推荐还没有剧照的：详情里有 TMDB 编号，就在后台取第一集的一张。
    pub(crate) fn want_pick_stills(&mut self) {
        if !self.stills.available() {
            return;
        }
        let wanted: Vec<(i64, u32)> = self
            .picks
            .clone()
            .unwrap_or_default()
            .into_iter()
            .filter_map(|id| {
                let episodes = self
                    .details_source
                    .cached(id)
                    .and_then(|info| info.details)
                    .map_or(0, |details| details::episode_count(&details) as i64);
                if self.pick_still(id, episodes).is_some() {
                    return None;
                }
                self.tmdb_of(id)
            })
            .collect();
        if wanted.is_empty() {
            return;
        }
        let stills = Arc::clone(&self.stills);
        self.in_background(move || {
            for (tv, season) in wanted {
                let _ = stills.fetch(tv, season, 1, 1);
            }
            Arrival::HomeStills
        });
    }

    /// 一部推荐的一张剧照，只看缓存：从第一集往后找，第一张有的。查过的记下。
    fn pick_still(&mut self, anime_id: i64, episodes: i64) -> Option<PathBuf> {
        if let Some(known) = self.pick_stills.get(&anime_id) {
            return known.clone();
        }
        let last = u32::try_from(episodes)
            .unwrap_or(1)
            .clamp(1, STILL_EPISODES);
        let found = self.tmdb_of(anime_id).and_then(|(tv, season)| {
            (1..=last)
                .find_map(|episode| self.stills.cached(tv, season, episode).into_iter().next())
        });
        self.pick_stills.insert(anime_id, found.clone());
        found
    }

    /// 推荐 `anime_id` 的卡，编号是 `id`：番名和海报用新番列表里的；开播日期、话数、类别、简介看缓存里的详情；
    /// 剧照看缓存里的 TMDB 剧照（没有时界面用虚化的海报）。
    fn pick_card(&mut self, id: i64, anime_id: i64) -> HomeShow {
        if let Some(card) = self.pick_cards.get(&anime_id) {
            return HomeShow { id, ..card.clone() };
        }
        let entry = self
            .season
            .iter()
            .flat_map(|season| &season.anime)
            .find(|anime| anime.id == anime_id)
            .cloned();
        let info = self
            .details_source
            .cached(anime_id)
            .and_then(|info| info.details);
        let episodes = info
            .as_ref()
            .map_or(0, |info| details::episode_count(info) as i64);
        let still = self.pick_still(anime_id, episodes);
        let title = entry
            .as_ref()
            .map(|entry| entry.title.clone())
            .or_else(|| info.as_ref().map(|info| info.anime_title.clone()))
            .unwrap_or_default();
        let picture = entry
            .and_then(|entry| entry.poster)
            .or_else(|| info.as_ref().and_then(|info| info.image_url.clone()));
        let (poster, has_poster) = poster(picture.as_deref());
        let card = HomeShow {
            id,
            anime_id,
            title,
            has_still: still.is_some(),
            still: still.map_or_else(|| MediaSource::new(String::new()), MediaSource::file),
            poster,
            has_poster,
            premiere: info
                .as_ref()
                .map(details::premiere_text)
                .unwrap_or_default(),
            episode_count: episodes,
            kind: info
                .as_ref()
                .map(|info| info.type_description.clone())
                .unwrap_or_default(),
            summary: info.as_ref().map(details::summary).unwrap_or_default(),
        };
        self.pick_cards.insert(anime_id, card.clone());
        card
    }

    /// 把推荐放进界面状态：前 [`HERO_PICKS`] 部上大卡（正在显示的那部不在了就换成第一部），后面的给右边小卡。
    pub(crate) fn publish_hero(&mut self) {
        let picks = self.picks.clone().unwrap_or_default();
        let (hero, side) = picks.split_at(picks.len().min(HERO_PICKS));
        let shows: Vec<HomeShow> = hero
            .iter()
            .enumerate()
            .map(|(at, anime_id)| self.pick_card(at as i64 + 1, *anime_id))
            .collect();
        self.state.side_picks = side
            .iter()
            .take(SIDE_PICKS)
            .enumerate()
            .map(|(at, anime_id)| self.pick_card(at as i64 + 1, *anime_id))
            .collect();
        let at = self
            .hero_key
            .and_then(|key| shows.iter().position(|show| show.anime_id == key))
            .unwrap_or(0);
        let shown = shows.get(at).cloned();
        self.hero_key = shown.as_ref().map(|show| show.anime_id);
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
            self.hero_key = Some(show.anime_id);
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
