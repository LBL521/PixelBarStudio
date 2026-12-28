//! One owner of the USB state. Music has one worker and one replaceable snapshot.
use crate::{
    agent::Agent,
    app::{Panel, Renderer},
    device::{self, Controller, Display, Outcome},
    music::{Music, Track},
    settings::Mode,
};
use pixelbar_core::{lyrics::NativeTrack, monitor::Fault, scene::EntryDelay};
use std::{
    os::windows::io::OwnedHandle,
    sync::{
        mpsc::{sync_channel, Receiver, RecvTimeoutError, SyncSender, TryRecvError},
        Arc, Mutex, MutexGuard,
    },
    thread,
    time::{Duration, Instant},
};
type Shared = Arc<Mutex<Panel>>;
fn lock<T>(s: &Mutex<T>) -> MutexGuard<'_, T> {
    s.lock().unwrap_or_else(|e| e.into_inner())
}
const POLL: Duration = Duration::from_millis(400);

#[derive(Default)]
struct Slot {
    request: Option<bool>,
    generation: u64,
    sample: Option<(Instant, Track)>,
}
impl Slot {
    fn set(&mut self, request: Option<bool>) -> bool {
        if self.request == request {
            return false;
        }
        self.generation = self.generation.wrapping_add(1);
        self.request = request;
        self.sample = None;
        true
    }
    fn current(&self) -> Option<Track> {
        let (at, song) = self.sample.as_ref()?;
        let age = at.elapsed().as_millis() as i64;
        if age > 2400 {
            return None;
        }
        let mut t = song.clone();
        if t.playing {
            t.position_ms = t.position_ms.saturating_add(age);
            if t.duration_ms > 0 {
                t.position_ms = t.position_ms.min(t.duration_ms)
            }
        }
        Some(t)
    }
}
struct Media {
    slot: Arc<Mutex<Slot>>,
    notify: SyncSender<()>,
}
impl Media {
    fn start() -> std::io::Result<Self> {
        let (notify, rx) = sync_channel(1);
        let slot = Arc::new(Mutex::new(Slot::default()));
        let latest = slot.clone();
        thread::Builder::new()
            .name("pixelbar-media".into())
            .spawn(move || {
                let mut music = Music::default();
                loop {
                    let (enabled, generation) = {
                        let s = lock(&latest);
                        (s.request, s.generation)
                    };
                    if let Some(online) = enabled {
                        let result = music.poll(online);
                        {
                            let mut s = lock(&latest);
                            if s.generation == generation {
                                s.sample = result.map(|t| (Instant::now(), t))
                            }
                        }
                        if matches!(
                            rx.recv_timeout(Duration::from_millis(650)),
                            Err(RecvTimeoutError::Disconnected)
                        ) {
                            break;
                        }
                    } else {
                        music = Music::default();
                        if rx.recv().is_err() {
                            break;
                        }
                    }
                }
            })?;
        Ok(Self { slot, notify })
    }
    fn poll(&self, request: Option<bool>) -> Option<Track> {
        let mut state = lock(&self.slot);
        if state.set(request) {
            let _ = self.notify.try_send(());
        }
        state.current()
    }
}

fn schedule(requests: Receiver<()>, mut tick: impl FnMut(bool) -> Duration) {
    let mut refresh = true;
    loop {
        match requests.try_recv() {
            Err(TryRecvError::Disconnected) => break,
            Ok(()) => refresh = true,
            _ => {}
        }
        refresh = match requests.recv_timeout(tick(refresh)) {
            Ok(()) => true,
            Err(RecvTimeoutError::Timeout) => false,
            Err(RecvTimeoutError::Disconnected) => break,
        }
    }
}

#[derive(Default)]
struct Worker {
    control: Controller,
    lease: Option<OwnedHandle>,
    agent: Agent,
    media: Option<Media>,
    render: Renderer,
    delay: EntryDelay,
    paused: bool,
    revision: u64,
    checked: Option<Instant>,
    monitor_note: Option<&'static str>,
}
impl Worker {
    fn claim(&mut self) -> Result<(), Fault> {
        if self.lease.is_none() {
            let name: Vec<_> = r"Local\PixelBarPocket_A160"
                .encode_utf16()
                .chain([0])
                .collect();
            self.lease = Some(device::reserve(&name)?.ok_or(Fault::Busy)?);
        }
        Ok(())
    }
    fn suspend(&mut self) {
        if let Some(media) = self.media.as_ref() {
            media.poll(None);
        }
        self.agent = Agent::default();
        self.delay.reset();
    }
    fn release(&mut self) -> Result<(), Fault> {
        self.suspend();
        if self.lease.is_some() {
            self.control.release()?;
            self.lease = None;
        }
        Ok(())
    }
    fn tick(
        &mut self,
        shared: &Shared,
        refresh: bool,
        local: Option<&NativeTrack>,
        now: u64,
    ) -> Duration {
        let (c, revision) = {
            let p = lock(shared);
            (p.config.clone(), p.revision)
        };
        let mode = c.mode;
        if revision != self.revision {
            self.revision = revision;
            self.monitor_note = None;
            self.paused = false;
            self.delay.reset();
            self.render = Renderer::default();
        }
        if mode == Mode::Monitor {
            let held = self.lease.is_some();
            if let Err(e) = self.release() {
                let mut p = lock(shared);
                p.status.record(Err(e));
                p.note = "恢复未确认，等待重试";
                return p.status.delay();
            }
            let status = device::read();
            let mut p = lock(shared);
            if held {
                self.monitor_note = Some("已停止同步，已释放控制");
            }
            if p.revision == revision {
                p.note = self.monitor_note.unwrap_or("仅读取状态，不更改音箱设置。");
            }
            p.status.record(status);
            return p.status.delay();
        }
        if self.claim().is_err() {
            let mut p = lock(shared);
            if p.revision == revision {
                p.config.mode = Mode::Monitor;
                p.note = "控制权被占用，请先退出 2.2 后再选择模式";
                self.monitor_note = Some(p.note);
            }
            return Duration::ZERO;
        }
        let mut next = POLL;
        let result = if self.paused {
            self.control
                .apply(Display::Observe, None)
                .map(|out| (out, "已手动切图，切回 2 / 10 可恢复智能场景"))
        } else {
            let songs = mode == Mode::Music || (mode == Mode::Smart && c.priority != 4);
            if songs && self.media.is_none() {
                self.media = Media::start().ok()
            }
            let track = self
                .media
                .as_ref()
                .and_then(|m| m.poll(songs.then_some(c.online)));
            let pose = if mode == Mode::Codex || (mode == Mode::Smart && c.priority != 3) {
                self.agent.poll()
            } else {
                0
            };
            let frame = self.render.frame(&c, pose, track.as_ref(), local, now);
            if lock(shared).revision != revision {
                return Duration::ZERO;
            }
            if matches!(frame.display(), Display::Lyric(_)) {
                next = Duration::from_millis(240)
            }
            let lamp = c.lamp.then_some((frame.color, c.level));
            self.control.apply(frame.display(), lamp).map(|out| {
                (
                    out,
                    if songs && self.media.is_none() {
                        "媒体线程暂不可用"
                    } else {
                        frame.note
                    },
                )
            })
        };
        let (action, mut note) = match result {
            Ok(ok) => ok,
            Err(f) => {
                self.delay.reset();
                self.checked = None;
                let mut p = lock(shared);
                p.note = f.message();
                p.status.record(Err(f));
                return p.status.delay();
            }
        };

        match action {
            Outcome::Yielded => {
                self.paused = true;
                self.suspend();
                note = "已手动切图，切回 2 / 10 可恢复智能场景";
            }
            Outcome::Entry | Outcome::Other => {
                if self.delay.confirm(action == Outcome::Entry, now) {
                    let mut p = lock(shared);
                    if p.revision == revision {
                        p.select(Mode::Smart)
                    }
                    return Duration::ZERO;
                }
                next = Duration::from_millis(self.delay.interval_ms());
            }
            Outcome::Synced => {}
        }
        let sample = if refresh
            || self
                .checked
                .is_none_or(|at| at.elapsed() >= Duration::from_secs(5))
        {
            self.checked = Some(Instant::now());
            Some(device::read())
        } else {
            None
        };
        let mut p = lock(shared);
        if p.revision == revision {
            p.note = note;
        }
        if let Some(s) = sample {
            p.status.record(s)
        }
        next
    }
}

pub fn run(
    shared: Shared,
    requests: Receiver<()>,
    local: Option<NativeTrack>,
) -> Result<(), &'static str> {
    let start = Instant::now();
    let mut worker = Worker::default();
    schedule(requests, |refresh| {
        worker.tick(
            &shared,
            refresh,
            local.as_ref(),
            start.elapsed().as_millis() as u64,
        )
    });
    if worker.release().is_err() {
        thread::sleep(Duration::from_millis(170));
        worker
            .release()
            .map_err(|_| "无法确认已恢复音箱显示和灯光，请检查 USB 连接。")?;
    }
    Ok(())
}
#[cfg(test)]
mod tests {
    use super::*;
    use pixelbar_core::monitor::{Snapshot, Status};
    use std::sync::mpsc::{sync_channel, TrySendError};
    fn poll(
        shared: Arc<Mutex<Status>>,
        requests: Receiver<()>,
        mut read: impl FnMut() -> Result<Snapshot, Fault>,
    ) {
        schedule(requests, |_| {
            let sample = read();
            let mut p = lock(&shared);
            p.record(sample);
            p.delay()
        })
    }
    #[test]
    fn changing_media_policy_drops_stale_snapshot() {
        let mut slot = Slot::default();
        assert!(slot.set(Some(true)));
        let first = slot.generation;
        slot.sample = Some((
            Instant::now(),
            Track {
                name: "test".into(),
                artist: String::new(),
                key: "k".into(),
                playing: true,
                position_ms: 1,
                duration_ms: 1,
                lyrics: None,
            },
        ));
        assert_eq!(slot.current().unwrap().position_ms, 1);
        assert!(!slot.set(Some(true)));
        assert!(slot.set(Some(false)));
        assert!(slot.current().is_none());
        assert_ne!(slot.generation, first);
        assert!(slot.set(None));
    }

    fn sample() -> Result<Snapshot, Fault> {
        let mut lamp = [0; 44];
        lamp[0] = 32;
        lamp[1] = 3;
        lamp[14] = 3;
        lamp[18] = 100;
        lamp[38] = 7;
        lamp[41] = 1;
        Snapshot::parse(&[0, 240, 180, 200, 0, 1, 2, 10, 255], &lamp, &[16, 12])
    }

    #[test]
    fn bursts_coalesce_and_do_not_block_the_worker() {
        let state = Arc::new(Mutex::new(Status::default()));
        let (tx, rx) = sync_channel(1);
        let mut sender = Some(tx);
        let mut calls = 0;
        poll(state.clone(), rx, || {
            assert!(state.try_lock().is_ok());
            calls += 1;
            if calls == 3 {
                sender.take();
                return sample();
            }
            let tx = sender.as_ref().unwrap();
            tx.try_send(()).unwrap();
            assert!(matches!(tx.try_send(()), Err(TrySendError::Full(()))));
            if calls == 1 {
                sample()
            } else {
                Err(Fault::Timeout)
            }
        });
        assert_eq!(state.lock().unwrap().counts(), (3, 2, 1));
    }

    fn unplug_scenario(mut query: impl FnMut() -> Result<Snapshot, Fault>) {
        let state = Arc::new(Mutex::new(Status::default()));
        let (tx, rx) = sync_channel(1);
        let mut sender = Some(tx);
        let mut calls = 0;
        let mut unplugged = Instant::now();
        poll(state.clone(), rx, || {
            calls += 1;
            match calls {
                1 => {
                    let result = query();
                    assert!(result.is_ok(), "first query: {result:?}");
                    sender.as_ref().unwrap().send(()).unwrap();
                    result
                }
                2 => {
                    unplugged = Instant::now();
                    Err(Fault::Missing)
                }
                3 => {
                    assert!(!state.lock().unwrap().connected());
                    assert!(unplugged.elapsed() >= Duration::from_millis(2900));
                    sender.take();
                    query()
                }
                _ => panic!("should have stopped"),
            }
        });
        let final_state = state.lock().unwrap();
        assert!(final_state.connected(), "{}", final_state.details());
        assert_eq!(final_state.counts(), (3, 2, 1));
    }

    #[test]
    fn reopens_after_simulated_disconnect_without_user_action() {
        unplug_scenario(sample);
    }

    #[test]
    #[ignore = "requires one connected A160; sends only status queries"]
    fn live_queries_around_injected_disconnect() {
        unplug_scenario(crate::device::read);
    }
}
