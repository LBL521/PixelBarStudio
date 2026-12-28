//! CloudMusic now-playing adapter. Polling and HID never wait for HTTP, and
//! rapid changes keep at most one in-flight lyrics request.
mod catalog;
mod http;
mod session;
pub(crate) mod sqlite;

use catalog::Recording;
use pixelbar_core::{lrc, lyrics::NativeTrack};
use std::{
    sync::{
        atomic::{AtomicBool, Ordering},
        Arc,
    },
    thread::{self, JoinHandle},
    time::{SystemTime, UNIX_EPOCH},
};

const LIMIT: usize = 1 << 20;

fn wall_ms() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis() as i64
}

#[derive(Clone)]
pub struct Track {
    pub name: String,
    pub artist: String,
    pub playing: bool,
    pub position_ms: i64,
    pub duration_ms: i64,
    pub key: String,
    pub lyrics: Option<Arc<NativeTrack>>,
}

#[derive(Default)]
struct Snapshot {
    name: String,
    artist: String,
    playing: bool,
    position: Option<i64>,
    duration: i64,
}

type LookupResult = Result<Option<Arc<NativeTrack>>, ()>;

fn prepare(original: &str, translated: Option<&str>) -> Option<Arc<NativeTrack>> {
    let original = lrc::parse(original).ok()?;
    if original.len() > 4096 || !original.iter().any(|(_, text, _)| !text.is_empty()) {
        return None;
    }
    let translated = translated
        .and_then(|s| lrc::parse(s).ok())
        .unwrap_or_default();
    let mut budget = LIMIT;
    let mut rows = Vec::with_capacity(original.len());
    for (time, text, inline) in &original {
        // Both inputs are sorted. Prefer inline translations and keep empty cues
        // empty so instrumental gaps never acquire nearby translated words.
        let mut other = inline.as_str();
        if !text.is_empty() && other.is_empty() && !translated.is_empty() {
            let i = translated.partition_point(|(at, _, _)| at < time);
            let closest = translated[i.saturating_sub(1)..(i + 1).min(translated.len())]
                .iter()
                .min_by_key(|(at, _, _)| at.abs_diff(*time));
            if let Some((_, translation, _)) =
                closest.filter(|(at, _, _)| at.abs_diff(*time) <= 350)
            {
                other = translation;
            }
        }
        // A single nearby translation may align to several stamps.
        budget = budget.checked_sub(text.len() + other.len())?;
        rows.push((*time, text.as_str(), other));
    }
    Some(Arc::new(NativeTrack::new(&rows, 32)))
}

struct Pending {
    cancel: Arc<AtomicBool>,
    task: JoinHandle<LookupResult>,
}

impl Pending {
    fn start(track: &Track, id: i64, online: bool) -> std::io::Result<Self> {
        let cancel = Arc::new(AtomicBool::new(false));
        let token = cancel.clone();
        let (name, artist) = (track.name.clone(), track.artist.clone());
        let task = thread::Builder::new()
            .name("pixelbar-lyrics".into())
            .spawn(move || {
                if let Some(text) = catalog::local(id, &name, &artist) {
                    if let Some(local) = prepare(&text, None) {
                        return Ok(Some(local));
                    }
                }
                if !online || id <= 0 {
                    return Ok(None);
                }
                http::lookup(id, &token)
            })?;
        Ok(Self { cancel, task })
    }
}

#[derive(Default)]
pub struct Music {
    session: session::Session,
    current: Option<Track>,
    recording: Recording,
    sampled_at: i64,
    latest_at: i64,
    search_at: i64,
    missed: bool,
    online: bool,
    pending: Option<Pending>,
    retry_at: i64,
    failures: usize,
}

impl Drop for Music {
    fn drop(&mut self) {
        self.invalidate();
    }
}

impl Music {
    pub fn poll(&mut self, online: bool) -> Option<Track> {
        if self.online != online {
            self.invalidate();
            self.online = online;
        }
        let Some(mut song) = self.session.read() else {
            return self.missing(wall_ms());
        };
        self.missed = false;
        let now = wall_ms();
        let changed = self.changed(&song);
        // CloudMusic can publish its media session before committing the history row.
        // Keep checking the newest row, but avoid repeatedly scanning large indexes.
        let mut matched = None;
        if changed || (song.playing && now >= self.latest_at) {
            let search = changed || (self.recording.id == 0 && now >= self.search_at);
            matched = catalog::find(&song, search);
            if search {
                self.search_at = now + 15_000;
            }
            self.latest_at = now
                + if matched.is_some_and(|r| r.started > 0) {
                    5000
                } else {
                    1500
                };
        }
        let sampled = wall_ms();
        if song.playing {
            // The media timestamp precedes the read-only catalog query.
            let delay = sampled.saturating_sub(now).clamp(0, 500);
            song.position = song.position.map(|p| p.saturating_add(delay));
        }
        self.update(song, matched, sampled);
        self.lookup(sampled);
        self.current.clone()
    }

    fn missing(&mut self, now: i64) -> Option<Track> {
        let age = now.saturating_sub(self.sampled_at);
        if self.missed || !(0..=2400).contains(&age) {
            self.invalidate();
            self.current = None;
            self.recording = Recording::default();
        }
        self.missed = true;
        // The UI timestamps every returned snapshot as new. Extrapolate once
        // without advancing our last successful sample or rewinding a lyric.
        let mut t = self.current.clone()?;
        if t.playing {
            t.position_ms = t.position_ms.saturating_add(age);
            if t.duration_ms > 0 {
                t.position_ms = t.position_ms.min(t.duration_ms);
            }
        }
        Some(t)
    }

    fn changed(&self, song: &Snapshot) -> bool {
        self.current
            .as_ref()
            .is_none_or(|t| t.name != song.name || t.artist != song.artist)
    }

    fn invalidate(&mut self) {
        if let Some(pending) = &self.pending {
            pending.cancel.store(true, Ordering::Relaxed);
            if pending.task.is_finished() {
                self.pending = None;
            }
        }
        self.retry_at = 0;
        self.failures = 0;
        if let Some(track) = self.current.as_mut() {
            track.lyrics = None;
        }
    }

    fn update(&mut self, song: Snapshot, matched: Option<Recording>, now: i64) {
        let fresh = self.changed(&song)
            || matched.is_some_and(|r| self.recording.id > 0 && self.recording.id != r.id);
        let previous = if fresh {
            Recording::default()
        } else {
            self.recording
        };
        let mut recording = matched.unwrap_or(previous);
        if recording.started == 0 {
            recording.started = previous.started;
        }
        if recording.duration == 0 {
            recording.duration = previous.duration;
        }
        if fresh || recording.id != previous.id {
            self.invalidate();
        }
        let elapsed = now.saturating_sub(recording.started);
        let mut duration = if song.duration > 0 {
            song.duration
        } else {
            recording.duration
        };
        let mut position = 0;
        if let Some(old) = self.current.as_ref().filter(|_| !fresh) {
            if duration <= 0 {
                duration = old.duration_ms;
            }
            position = old.position_ms;
            if old.playing {
                position = position.saturating_add(now.saturating_sub(self.sampled_at).max(0));
            }
            // A newly committed row may refine startup or confirm a repeat.
            // Stale rows and pauses must never undo a manual seek.
            if old.playing
                && song.playing
                && recording.started > previous.started
                && recording.started >= self.sampled_at - 4000
                && (0..duration).contains(&elapsed)
                && ((previous.started == 0 && position < 5000) || position > duration - 4000)
            {
                position = elapsed;
            }
        } else if recording.started > 0 && (0..duration).contains(&elapsed) {
            position = elapsed;
        }
        position = song.position.unwrap_or(position).max(0);
        if duration > 0 {
            position = position.min(duration);
        }
        if fresh {
            let key = format!("cloudmusic\n{}\n{}", song.name, song.artist);
            self.current = Some(Track {
                name: song.name,
                artist: song.artist,
                playing: song.playing,
                position_ms: position,
                duration_ms: duration,
                key,
                lyrics: None,
            });
        } else if let Some(track) = self.current.as_mut() {
            track.position_ms = position;
            track.duration_ms = duration;
            track.playing = song.playing;
        }
        self.recording = recording;
        self.sampled_at = now;
    }

    fn failed(&mut self, now: i64) {
        self.retry_at = match [2000, 6000, 15_000].get(self.failures) {
            Some(delay) => now + delay,
            None => i64::MAX,
        };
        self.failures += 1;
    }

    fn lookup(&mut self, now: i64) {
        let Some(current) = self.current.as_mut() else {
            return;
        };
        if let Some(pending) = &self.pending {
            if !current.playing {
                pending.cancel.store(true, Ordering::Relaxed);
            }
            if !pending.task.is_finished() {
                return;
            }
        }
        if let Some(done) = self.pending.take() {
            let result = done.task.join();
            // Cancellation is per request, so even an A → B → A skip cannot
            // publish an old completion into the newest track.
            if !done.cancel.load(Ordering::Relaxed) {
                match result {
                    Ok(Ok(lyrics)) => {
                        current.lyrics = lyrics;
                        self.retry_at = i64::MAX;
                    }
                    _ => self.failed(now),
                }
                return;
            }
        }
        if current.playing && now >= self.retry_at && current.lyrics.is_none() {
            match Pending::start(current, self.recording.id, self.online) {
                Ok(task) => self.pending = Some(task),
                Err(_) => self.failed(now),
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn song(name: &str, position: Option<i64>) -> Snapshot {
        Snapshot {
            name: name.into(),
            playing: true,
            position,
            duration: 60_000,
            ..Snapshot::default()
        }
    }

    #[test]
    fn single_miss_does_not_rewind_or_keep_stale_sessions_alive() {
        let mut music = Music::default();
        music.update(song("A", Some(100)), None, 1000);
        assert_eq!(music.missing(1650).unwrap().position_ms, 750);
        assert!(music.missing(2300).is_none());
        assert!(music.current.is_none());
        let mut music = Music::default();
        music.update(song("A", Some(100)), None, 1000);
        assert!(music.missing(4000).is_none());
    }

    #[test]
    fn pause_resume_seek_and_missing_database_row() {
        let mut music = Music::default();
        let row = Recording {
            id: 1,
            started: 10_000,
            duration: 60_000,
        };
        music.update(song("A", None), Some(row), 12_000);
        assert_eq!(music.current.as_ref().unwrap().position_ms, 2000);
        let mut paused = song("A", Some(12_345));
        paused.playing = false;
        music.update(paused, None, 13_000);
        music.update(song("A", None), None, 40_000);
        assert_eq!(music.current.as_ref().unwrap().position_ms, 12_345);
        music.update(song("A", Some(20)), Some(row), 41_000);
        assert_eq!(music.current.as_ref().unwrap().position_ms, 20);
        assert_eq!(music.recording.id, 1);
        music.update(song("B", None), None, 42_000);
        assert_eq!(music.current.as_ref().unwrap().position_ms, 0);
        assert_eq!(music.recording.id, 0);
    }

    #[test]
    fn late_identification_retries_lookup_and_preserves_clock() {
        let mut music = Music::default();
        music.update(song("A", None), None, 100_000);
        music.retry_at = i64::MAX;
        music.update(
            song("A", None),
            Some(Recording {
                id: 7,
                duration: 60_000,
                started: 99_800,
            }),
            101_000,
        );
        assert_eq!(music.retry_at, 0);
        assert_eq!(music.current.as_ref().unwrap().position_ms, 1200);
        music.update(
            song("A", None),
            Some(Recording {
                id: 7,
                duration: 60_000,
                started: 109_000,
            }),
            110_000,
        );
        assert_eq!(music.current.as_ref().unwrap().position_ms, 10_200);
        music.update(
            song("A", None),
            Some(Recording {
                id: 8,
                duration: 60_000,
                started: 0,
            }),
            111_000,
        );
        assert_eq!(music.current.as_ref().unwrap().position_ms, 0);
    }

    #[test]
    fn replaced_requests_cannot_publish_even_if_title_returns() {
        let mut music = Music::default();
        music.update(song("A", None), None, 1000);
        let token = Arc::new(AtomicBool::new(false));
        music.pending = Some(Pending {
            cancel: token.clone(),
            task: thread::spawn(|| Ok(prepare("[00:01]fixture", None))),
        });
        music.update(song("B", None), None, 2000);
        assert!(token.load(Ordering::Relaxed));
        music.update(song("A", None), None, 3000);
        // Never launch a real lookup in a test.
        music.retry_at = i64::MAX;
        while music.pending.is_some() {
            music.lookup(3000);
            thread::yield_now();
        }
        assert!(music.current.as_ref().unwrap().lyrics.is_none());
    }

    #[test]
    fn transient_failures_back_off_then_stop_until_reset() {
        let mut music = Music::default();
        for delay in [2000, 6000, 15_000] {
            music.failed(100);
            assert_eq!(music.retry_at, delay + 100);
        }
        music.failed(100);
        assert_eq!(music.retry_at, i64::MAX);
        music.invalidate();
        assert_eq!(music.retry_at, 0);
    }
}
