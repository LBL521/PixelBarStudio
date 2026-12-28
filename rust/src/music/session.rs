//! Read the CloudMusic transport session without changing playback or requesting artwork.
use super::{wall_ms, Snapshot};
use std::{
    marker::PhantomData,
    rc::Rc,
    thread,
    time::{Duration, Instant},
};
use windows::{
    core::RuntimeType,
    Foundation::{AsyncStatus, IAsyncOperation},
    Media::Control::{
        GlobalSystemMediaTransportControlsSessionManager as Manager,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus as Playback,
    },
    Win32::System::WinRT::{RoInitialize, RoUninitialize, RO_INIT_MULTITHREADED},
};

// Keep COM objects on the polling worker and release them before thread
// teardown. A session cannot move to a different apartment.
#[derive(Default)]
pub(super) struct Session {
    manager: Option<Manager>,
    initialized: bool,
    local: PhantomData<Rc<()>>,
}

impl Drop for Session {
    fn drop(&mut self) {
        self.manager.take();
        if self.initialized {
            // SAFETY: balanced with RoInitialize on this same thread.
            unsafe { RoUninitialize() };
        }
    }
}

fn wait<T: RuntimeType + 'static>(operation: IAsyncOperation<T>) -> Option<T> {
    let start = Instant::now();
    while operation.Status().ok()? == AsyncStatus::Started {
        if start.elapsed() >= Duration::from_millis(400) {
            let _ = operation.Cancel();
            return None;
        }
        thread::sleep(Duration::from_millis(4));
    }
    operation.GetResults().ok()
}

fn progress(position: i64, end: i64, lag: i64, playing: bool, rate: f64) -> Option<i64> {
    if position < 0 || (end <= 0 && position == 0) {
        return None;
    }
    let mut ms = position;
    if playing && (1..3_600_000).contains(&lag) {
        let rate = if (0.1..=8.0).contains(&rate) {
            rate
        } else {
            1.0
        };
        ms = ms.saturating_add((lag as f64 * rate) as i64);
    }
    Some(if end > 0 { ms.min(end) } else { ms })
}

impl Session {
    pub(super) fn read(&mut self) -> Option<Snapshot> {
        if !self.initialized {
            // SAFETY: a dedicated worker initializes a single MTA apartment.
            unsafe {
                RoInitialize(RO_INIT_MULTITHREADED).ok()?;
            }
            self.initialized = true;
        }
        let cached = &mut self.manager;
        if cached.is_none() {
            *cached = wait(Manager::RequestAsync().ok()?);
        }
        let Ok(sessions) = cached.as_ref()?.GetSessions() else {
            *cached = None; // e.g. a restarted media service
            return None;
        };
        let mut selected = None;
        for i in 0..sessions.Size().ok()?.min(64) {
            let Ok(session) = sessions.GetAt(i) else {
                continue;
            };
            let Ok(source) = session.SourceAppUserModelId() else {
                continue;
            };
            if !source
                .to_string()
                .to_ascii_lowercase()
                .contains("cloudmusic")
            {
                continue;
            }
            let Ok(info) = session.GetPlaybackInfo() else {
                continue;
            };
            let Ok(status) = info.PlaybackStatus() else {
                continue;
            };
            let playing = status == Playback::Playing;
            if playing || (status == Playback::Paused && selected.is_none()) {
                selected = Some((session, info, playing));
                if playing {
                    break;
                }
            }
        }
        let (session, info, playing) = selected?;
        let properties = wait(session.TryGetMediaPropertiesAsync().ok()?)?;
        let name = properties.Title().ok()?.to_string().trim().to_owned();
        let artist = properties
            .Artist()
            .unwrap_or_default()
            .to_string()
            .trim()
            .to_owned();
        if name.is_empty() || name.len() > 1024 || artist.len() > 1024 {
            return None;
        }
        let mut current = Snapshot {
            name,
            artist,
            playing,
            ..Snapshot::default()
        };
        if let Ok(timeline) = session.GetTimelineProperties() {
            current.duration = timeline
                .EndTime()
                .map_or(0, |t| (t.Duration / 10000).max(0));
            let lag = timeline.LastUpdatedTime().map_or(0, |t| {
                wall_ms() - (t.UniversalTime / 10000 - 11_644_473_600_000)
            });
            let rate = info.PlaybackRate().and_then(|r| r.Value()).unwrap_or(1.0);
            if let Ok(t) = timeline.Position() {
                current.position =
                    progress(t.Duration / 10000, current.duration, lag, playing, rate);
            }
        }
        Some(current)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn timeline_respects_pause_speed_missing_clock_and_end() {
        assert_eq!(progress(10, 5000, 400, false, 1.0), Some(10));
        assert_eq!(progress(10, 5000, 400, true, 1.5), Some(610));
        assert_eq!(progress(10, 5000, i64::MAX, true, 1.0), Some(10));
        assert_eq!(progress(10, 5000, 5600, true, 1.0), Some(5000));
        assert_eq!(progress(0, 0, 500, true, 1.0), None);
    }
}
