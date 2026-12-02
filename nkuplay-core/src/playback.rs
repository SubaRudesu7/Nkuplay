//! 引擎直接控制播放器：打开、播放、暂停、跳转、音量。正式运行时是 `nkuplay_mpv`，
//! 测试里换成只记下调用的 [`tests::Fake`]。
//!
//! 倍速、字幕、弹幕这些不经过这里，引擎直接交给 `nkuplay_mpv`（没有内核时它们什么也不做）。

use nkuplay_protocol::{PlayPhase, Playback};

/// 播放器收到的状态，交给 [`Player::observe`] 给的回调。
pub use nkuplay_mpv::Observation;

/// 引擎控制播放器用的几件事。
pub trait Player: Send {
    fn load(&self, url: &str);
    fn unload(&self);
    fn play(&self);
    fn pause(&self);
    fn seek(&self, position_ms: i64);
    fn set_volume(&self, volume: f64);
    fn set_muted(&self, muted: bool);
    /// 以后播放器的状态变了就交给 `observer`（在别的线程上调用）。
    fn observe(&self, observer: Box<dyn Fn(Observation) + Send>);
    /// 应用要退出了：把播放器整个关掉。
    fn shutdown(&self);
}

/// libmpv。
pub struct Mpv;

impl Player for Mpv {
    fn load(&self, url: &str) {
        nkuplay_mpv::load(url);
    }

    fn unload(&self) {
        nkuplay_mpv::unload();
    }

    fn play(&self) {
        nkuplay_mpv::play();
    }

    fn pause(&self) {
        nkuplay_mpv::pause();
    }

    fn seek(&self, position_ms: i64) {
        nkuplay_mpv::seek(position_ms);
    }

    fn set_volume(&self, volume: f64) {
        nkuplay_mpv::set_volume(volume);
    }

    fn set_muted(&self, muted: bool) {
        nkuplay_mpv::set_muted(muted);
    }

    fn observe(&self, observer: Box<dyn Fn(Observation) + Send>) {
        nkuplay_mpv::observe(observer);
    }

    fn shutdown(&self) {
        nkuplay_mpv::shutdown();
    }
}

/// 播放器的状态换成协议里的。
pub fn playback_of(observation: &Observation) -> Playback {
    use nkuplay_mpv::Phase;
    Playback {
        phase: match observation.phase {
            Phase::Idle => PlayPhase::Idle,
            Phase::Loading => PlayPhase::Loading,
            Phase::Playing => PlayPhase::Playing,
            Phase::Paused => PlayPhase::Paused,
            Phase::Buffering => PlayPhase::Buffering,
            Phase::Ended => PlayPhase::Ended,
            Phase::Failed => PlayPhase::Failed,
        },
        position_ms: observation.position_ms,
        duration_ms: observation.duration_ms,
        seekable: observation.seekable,
    }
}

#[cfg(test)]
pub mod tests {
    use super::*;
    use std::sync::{Arc, Mutex};

    /// 假播放器收到的一次调用。
    #[derive(Clone, Debug, PartialEq)]
    pub enum Call {
        Load(String),
        Unload,
        Play,
        Pause,
        Seek(i64),
        Volume(f64),
        Muted(bool),
        Shutdown,
    }

    /// 只记下调用的播放器；`observer` 是引擎给的回调，测试用它假装播放器报了状态。
    #[derive(Clone, Default)]
    pub struct Fake {
        pub calls: Arc<Mutex<Vec<Call>>>,
        pub observer: Arc<Mutex<Option<Box<dyn Fn(Observation) + Send>>>>,
    }

    impl Fake {
        /// 收到过的调用，取走。
        pub fn take(&self) -> Vec<Call> {
            std::mem::take(&mut self.calls.lock().unwrap())
        }

        /// 收到过的跳转，取走全部调用。
        pub fn seeks(&self) -> Vec<i64> {
            self.take()
                .into_iter()
                .filter_map(|call| match call {
                    Call::Seek(position) => Some(position),
                    _ => None,
                })
                .collect()
        }

        fn push(&self, call: Call) {
            self.calls.lock().unwrap().push(call);
        }
    }

    impl Player for Fake {
        fn load(&self, url: &str) {
            self.push(Call::Load(url.to_string()));
        }

        fn unload(&self) {
            self.push(Call::Unload);
        }

        fn play(&self) {
            self.push(Call::Play);
        }

        fn pause(&self) {
            self.push(Call::Pause);
        }

        fn seek(&self, position_ms: i64) {
            self.push(Call::Seek(position_ms));
        }

        fn set_volume(&self, volume: f64) {
            self.push(Call::Volume(volume));
        }

        fn set_muted(&self, muted: bool) {
            self.push(Call::Muted(muted));
        }

        fn observe(&self, observer: Box<dyn Fn(Observation) + Send>) {
            *self.observer.lock().unwrap() = Some(observer);
        }

        fn shutdown(&self) {
            self.push(Call::Shutdown);
        }
    }

    /// 播放器报的一次状态：在播，播到 `position_ms`，总长 `duration_ms`。
    pub fn playing(position_ms: i64, duration_ms: i64) -> Observation {
        Observation {
            phase: nkuplay_mpv::Phase::Playing,
            position_ms,
            duration_ms: Some(duration_ms),
            seekable: true,
            volume: 1.0,
            muted: false,
            error: None,
        }
    }
}
