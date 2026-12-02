//! 引擎的运行方式：一个线程独占引擎，从一个收件箱收消息——界面的命令、后台任务做完的通知、
//! 播放器报的状态——到了定时的时刻自己醒来。每处理完一批，把变了的状态、播放器的状态和
//! 要平台做的事交给 [`Listener`]。各平台的界面（经 `nkuplay-ffi`）只和 [`Runtime`] 打交道。

use crate::NkuplayEngine;
use crate::playback::Observation;
use nkuplay_protocol::{Command, CommandError, Effect, Engine, Playback, State};
use std::sync::mpsc::{Receiver, RecvTimeoutError, Sender, channel};
use std::thread::JoinHandle;
use std::time::{Duration, Instant};

/// 收引擎消息的一方。都在引擎线程上调用：要更新界面的转到界面线程去做，别在这里等。
pub trait Listener: Send + 'static {
    /// 状态变了。启动时先交一次。
    fn state(&self, state: &State);
    /// 播放器的状态变了，最多每 100 毫秒一次。
    fn playback(&self, playback: &Playback);
    /// 要平台替引擎做的事。
    fn effect(&self, effect: Effect);
    /// 一条命令没能执行。
    fn failed(&self, command: &Command, error: &CommandError);
}

enum Input {
    Command(Command),
    /// 后台任务做完了，结果在引擎的收件箱里。
    Wake,
    Player(Observation),
    /// 应用要退出了；做完回话。
    Stop(Sender<()>),
}

/// 一批最多收这么多条就交一次状态，免得命令一直来、状态一直不交。
const BATCH: usize = 64;
/// 退出时最多等引擎这么久。
const STOP_TIMEOUT: Duration = Duration::from_secs(5);

/// 在自己线程上运行着的引擎。丢掉它就停下引擎（同 [`Runtime::stop`]）。
pub struct Runtime {
    inbox: Sender<Input>,
    thread: Option<JoinHandle<()>>,
}

impl Runtime {
    /// 在新线程上用 `make` 造出引擎并开始运行。引擎在它自己的线程上造，所以不要求能跨线程传。
    pub fn start(
        make: impl FnOnce() -> NkuplayEngine + Send + 'static,
        listener: impl Listener,
    ) -> Self {
        let (inbox, messages) = channel();
        let sender = inbox.clone();
        let thread = std::thread::Builder::new()
            .name("Nkuplay engine".into())
            .spawn(move || run(make(), &messages, sender, &listener))
            .expect("the engine thread starts");
        Self {
            inbox,
            thread: Some(thread),
        }
    }

    /// 排进一条命令，不等它执行；失败时由 [`Listener::failed`] 告诉。
    pub fn send(&self, command: Command) {
        let _ = self.inbox.send(Input::Command(command));
    }

    /// 停下引擎：记下看到哪里，关掉播放器，等线程结束（最多 5 秒）。
    pub fn stop(mut self) {
        self.stop_now();
    }

    fn stop_now(&mut self) {
        let Some(thread) = self.thread.take() else {
            return;
        };
        let (done, finished) = channel();
        if self.inbox.send(Input::Stop(done)).is_ok() && finished.recv_timeout(STOP_TIMEOUT).is_ok()
        {
            let _ = thread.join();
        }
    }
}

impl Drop for Runtime {
    fn drop(&mut self) {
        self.stop_now();
    }
}

/// 引擎线程：收消息、做定时的事、交出变化，直到收到停下。
fn run(
    mut engine: NkuplayEngine,
    messages: &Receiver<Input>,
    inbox: Sender<Input>,
    listener: &impl Listener,
) {
    let wake = inbox.clone();
    engine.set_waker(move || {
        let _ = wake.send(Input::Wake);
    });
    engine.watch_player(move |observation| {
        let _ = inbox.send(Input::Player(observation));
    });
    let mut shown = Shown {
        state: engine.state().clone(),
        playback: engine.playback().clone(),
    };
    listener.state(&shown.state);

    loop {
        let first = match engine.next_timer() {
            Some(at) => match messages.recv_timeout(at.saturating_duration_since(Instant::now())) {
                Ok(input) => Some(input),
                Err(RecvTimeoutError::Timeout) => None,
                Err(RecvTimeoutError::Disconnected) => return,
            },
            None => match messages.recv() {
                Ok(input) => Some(input),
                Err(_) => return,
            },
        };
        let more = std::iter::from_fn(|| messages.try_recv().ok()).take(BATCH);
        let mut stop = None;
        for input in first.into_iter().chain(more) {
            match input {
                Input::Command(command) => {
                    if let Err(error) = command.clone().apply(&mut engine) {
                        listener.failed(&command, &error);
                    }
                }
                Input::Wake => engine.wake(),
                Input::Player(observation) => engine.observe_player(&observation, Instant::now()),
                Input::Stop(done) => {
                    stop = Some(done);
                    break;
                }
            }
        }
        if let Some(done) = stop {
            engine.stop();
            shown.publish(&mut engine, listener);
            let _ = done.send(());
            return;
        }
        engine.run_timers(Instant::now());
        shown.publish(&mut engine, listener);
    }
}

/// 上次交给界面的，用来只交变了的。
struct Shown {
    state: State,
    playback: Playback,
}

impl Shown {
    fn publish(&mut self, engine: &mut NkuplayEngine, listener: &impl Listener) {
        for effect in engine.take_effects() {
            listener.effect(effect);
        }
        if *engine.state() != self.state {
            self.state = engine.state().clone();
            listener.state(&self.state);
        }
        if *engine.playback() != self.playback {
            self.playback = engine.playback().clone();
            listener.playback(&self.playback);
        }
    }
}
