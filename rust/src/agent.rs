//! Read-only Codex follow mode. Only paths, offsets and event times survive a
//! poll. No title, message, command or tool result is sent to the tray or HID.
use crate::music::sqlite::Db;
use std::{
    env,
    fs::{self, File},
    io::{self, Read, Seek, SeekFrom},
    path::{Path, PathBuf},
    time::{Duration, Instant, SystemTime, UNIX_EPOCH},
};

const BLOCK: usize = 32 * 1024;
const HEADER: usize = 192;
const MAX_SCAN: u64 = 4 * 1024 * 1024;

#[derive(Default)]
pub(crate) struct Agent {
    readers: Vec<(PathBuf, Reader)>,
    last_poll: Option<Instant>,
    indexed: Option<Instant>,
}

impl Agent {
    pub(crate) fn poll(&mut self) -> u8 {
        let now = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap_or_default()
            .as_millis() as u64;
        if self
            .last_poll
            .is_none_or(|t| t.elapsed() >= Duration::from_secs(1))
        {
            self.last_poll = Some(Instant::now());
            if self
                .indexed
                .is_none_or(|t| t.elapsed() >= Duration::from_secs(2))
            {
                if let Some(paths) = recent_sessions() {
                    self.readers.retain(|(p, _)| paths.contains(p));
                    for path in paths {
                        if !self.readers.iter().any(|(p, _)| *p == path) {
                            self.readers.push((path, Reader::default()));
                        }
                    }
                    self.indexed = Some(Instant::now());
                } else if self
                    .indexed
                    .is_none_or(|t| t.elapsed() >= Duration::from_secs(5))
                {
                    self.readers.clear();
                }
            }
            for (path, reader) in &mut self.readers {
                reader.update(path);
            }
        }
        // A recent finish takes precedence briefly, then reveal another running turn.
        latest(self.readers.iter().map(|(_, reader)| reader), now)
    }
}

fn latest<'a>(readers: impl Iterator<Item = &'a Reader>, now: u64) -> u8 {
    readers
        .filter(|r| r.live(now))
        .max_by_key(|r| r.stamp)
        .map_or(0, |r| r.pose)
}

fn index_sql(with_source: bool) -> String {
    let extra = if with_source {
        "AND (source IS NULL OR source NOT LIKE '%subagent%')"
    } else {
        ""
    };
    format!(
        "SELECT rollout_path FROM threads WHERE archived=0 AND agent_role IS NULL {extra} \
         AND updated_at >= CAST(strftime('%s','now') AS INTEGER)-3600 ORDER BY updated_at DESC LIMIT 8"
    )
}

fn recent_sessions() -> Option<Vec<PathBuf>> {
    let home = env::var_os("CODEX_HOME")
        .filter(|v| !v.is_empty())
        .map(PathBuf::from)
        .or_else(|| Some(PathBuf::from(env::var_os("USERPROFILE")?).join(".codex")))?;
    let index = fs::read_dir(&home)
        .ok()?
        .flatten()
        .filter_map(|entry| {
            let name = entry.file_name();
            let version = name
                .to_str()?
                .strip_prefix("state_")?
                .strip_suffix(".sqlite")?;
            version.parse::<u32>().ok()?;
            let meta = entry.metadata().ok()?;
            if !meta.is_file() {
                return None;
            }
            Some((meta.modified().ok()?, entry.path()))
        })
        .max_by_key(|(mtime, _)| *mtime)?
        .1;
    let sessions = home.join("sessions");
    let root = sessions.canonicalize().ok()?;
    let db = Db::open(&index)?;
    let query = |with_source| {
        let mut paths = Vec::new();
        db.query(&index_sql(with_source), None, |row| {
            if let Some(path) = row
                .text(0)
                .as_deref()
                .and_then(|s| session_path(&root, &sessions, s))
            {
                paths.push(path);
            }
            Some(())
        })?;
        Some(paths)
    };
    // Fall back to the older role-only schema only if the source field is
    // absent. A locked or slow database must never weaken the child filter.
    query(true).or_else(|| {
        let mut has_source = false;
        db.query(
            "SELECT name FROM pragma_table_info('threads') WHERE name='source'",
            None,
            |_| {
                has_source = true;
                Some(())
            },
        )?;
        if has_source {
            None
        } else {
            query(false)
        }
    })
}

// Rebuild the path beneath the local sessions directory. Never open an
// arbitrary path from SQLite, even when it points to a valid JSONL file.
fn session_path(root: &Path, sessions: &Path, raw: &str) -> Option<PathBuf> {
    let name = Path::new(raw).file_name()?.to_str()?;
    let stem = name.strip_prefix("rollout-")?.strip_suffix(".jsonl")?;
    let (date, id) = stem.split_once('T')?;
    if date.len() != 10
        || !date.is_ascii()
        || id.is_empty()
        || !id.bytes().all(|c| c.is_ascii_hexdigit() || c == b'-')
    {
        return None;
    }
    let (year, md) = date.split_once('-')?;
    let (month, day) = md.split_once('-')?;
    if (year.len(), month.len(), day.len()) != (4, 2, 2)
        || ![year, month, day]
            .iter()
            .all(|s| s.bytes().all(|c| c.is_ascii_digit()))
    {
        return None;
    }
    let relative = Path::new(year).join(month).join(day).join(name);
    let candidate = root.join(&relative);
    let simple = |s: &str| s.strip_prefix(r"\\?\").unwrap_or(s).replace('/', r"\");
    // A relocated Codex home may be reached through a directory junction.
    let indexed = simple(raw);
    if !indexed.eq_ignore_ascii_case(&simple(candidate.to_str()?))
        && !indexed.eq_ignore_ascii_case(&simple(sessions.join(relative).to_str()?))
    {
        return None;
    }
    let path = candidate.canonicalize().ok()?;
    path.starts_with(root).then_some(path)
}

#[derive(Default, Clone, Copy)]
struct Reader {
    observed: u64,
    modified: Option<SystemTime>,
    complete: u64,
    stamp: u64,
    activity: u64,
    pose: u8,
}

impl Reader {
    fn live(&self, now: u64) -> bool {
        if self.stamp > now.saturating_add(5_000) {
            return false;
        }
        match self.pose {
            1 => {
                self.activity <= now.saturating_add(5_000)
                    && now.saturating_sub(self.activity) < 1_800_000
            }
            2 | 3 => now.saturating_sub(self.stamp) < 18_000,
            _ => false,
        }
    }

    fn update(&mut self, path: &Path) {
        let Ok(meta) = fs::metadata(path) else {
            *self = Self::default();
            return;
        };
        let len = meta.len();
        let modified = meta.modified().ok();
        if self.observed == len && self.modified == modified {
            return;
        }
        if len <= self.observed {
            *self = Self::default();
        }
        let mut next = *self;
        // Commit offsets only if a concurrent rotation didn't interrupt this read.
        if File::open(path)
            .and_then(|mut f| next.scan(&mut f, len))
            .is_ok()
        {
            next.observed = len;
            next.modified = modified;
            *self = next;
        }
    }

    fn scan(&mut self, file: &mut (impl Read + Seek), len: u64) -> io::Result<()> {
        // Search backwards, stopping at the latest transition. Overlap captures
        // headers spanning a block edge without ever assembling a large JSON row.
        let mut buf = [0u8; BLOCK + HEADER];
        let limit = self
            .complete
            .saturating_sub(1)
            .max(len.saturating_sub(MAX_SCAN));
        let mut high = len;
        let mut row_end: Option<u64> = None;
        let mut activity = None;
        while high > limit {
            let low = high.saturating_sub(BLOCK as u64).max(limit);
            let span = (high - low) as usize;
            let size = span + (len - high).min(HEADER as u64) as usize;
            file.seek(SeekFrom::Start(low))?;
            file.read_exact(&mut buf[..size])?;
            let starts = (0..span)
                .rev()
                .filter(|&i| buf[i] == b'\n')
                .map(|i| i + 1)
                .chain((low == 0).then_some(0));
            for i in starts {
                let start = low + i as u64;
                if let Some(stop) = row_end {
                    let take = (stop - start).min(HEADER as u64) as usize;
                    if let Some((stamp, pose)) = event(&buf[i..i + take]) {
                        self.activity = *activity.get_or_insert(stamp);
                        if pose != 0 {
                            self.stamp = stamp;
                            self.pose = pose;
                            return Ok(());
                        }
                    }
                } else {
                    // An unfinished final line belongs to the next poll.
                    self.complete = start;
                }
                row_end = Some(start.saturating_sub(1));
            }
            high = low;
        }
        Ok(())
    }
}

// Deliberately anchored at the JSONL record boundary. Marker-like text in
// quoted user or tool content must never trigger a display change.
fn event(bytes: &[u8]) -> Option<(u64, u8)> {
    let ascii = bytes
        .iter()
        .position(|b| !b.is_ascii())
        .unwrap_or(bytes.len());
    let line = std::str::from_utf8(&bytes[..ascii])
        .ok()?
        .strip_prefix(r#"{"timestamp":""#)?;
    let (time, mut rest) = line.split_once("\",")?;
    if let Some(field) = rest
        .strip_prefix(r#""seq":"#)
        .or_else(|| rest.strip_prefix(r#""ordinal":"#))
    {
        let (seq, after) = field.split_once(',')?;
        seq.parse::<u64>().ok()?;
        rest = after;
    }
    let pose = if let Some(payload) = rest.strip_prefix(r#""type":"event_msg","payload":{"type":""#)
    {
        match payload.split_once('"')?.0 {
            "task_started" => 1,
            "task_complete" => 2,
            "turn_aborted" | "task_aborted" | "turn_failed" | "task_failed" => 3,
            _ => 0,
        }
    } else if rest.starts_with(r#""type":"response_item","payload":{"type":""#) {
        0
    } else {
        return None;
    };
    Some((utc_millis(time)?, pose))
}

// Codex writes UTC timestamps. Keep milliseconds for ordering concurrent turns.
fn utc_millis(time: &str) -> Option<u64> {
    let body = time
        .strip_suffix('Z')
        .or_else(|| time.strip_suffix("+00:00"))?;
    let (date, clock) = body.split_once('T')?;
    let (year, md) = date.split_once('-')?;
    let (month, day) = md.split_once('-')?;
    let (hour, ms) = clock.split_once(':')?;
    let (min, sec) = ms.split_once(':')?;
    let (sec, fraction) = sec.split_once('.').unwrap_or((sec, ""));
    if year.len() != 4
        || [month, day, hour, min, sec].iter().any(|s| s.len() != 2)
        || !fraction.bytes().all(|c| c.is_ascii_digit())
    {
        return None;
    }
    let y = year.parse::<u64>().ok()?;
    let m = month.parse::<usize>().ok()?.checked_sub(1)?;
    let d = day.parse::<u64>().ok()?;
    let h = hour.parse::<u64>().ok()?;
    let min = min.parse::<u64>().ok()?;
    let s = sec.parse::<u64>().ok()?;
    let leap = y % 4 == 0 && (y % 100 != 0 || y % 400 == 0);
    let lengths = [
        31,
        if leap { 29 } else { 28 },
        31,
        30,
        31,
        30,
        31,
        31,
        30,
        31,
        30,
        31,
    ];
    if y < 1970 || d == 0 || d > *lengths.get(m)? || h > 23 || min > 59 || s > 59 {
        return None;
    }
    let prev = y - 1;
    // 477 leap days before 1970.
    let days = (y - 1970) * 365 + prev / 4 - prev / 100 + prev / 400 - 477
        + lengths[..m].iter().sum::<u64>()
        + d
        - 1;
    let millis = fraction
        .bytes()
        .chain([b'0'; 3])
        .take(3)
        .fold(0u64, |v, c| v * 10 + u64::from(c - b'0'));
    Some((((days * 24 + h) * 60 + min) * 60 + s) * 1000 + millis)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::io::Cursor;

    const START: &str = r#"{"timestamp":"2026-01-01T00:00:00.100Z","seq":10,"type":"event_msg","payload":{"type":"task_started"}}"#;
    const DONE: &str = r#"{"timestamp":"2026-01-01T00:00:02.100Z","ordinal":15,"type":"event_msg","payload":{"type":"task_complete"}}"#;
    const TOOL: &str = r#"{"timestamp":"2026-01-01T00:00:01.100Z","type":"response_item","payload":{"type":"function_call_output","output":"task_complete"}}"#;

    fn read(reader: &mut Reader, text: &str) {
        reader
            .scan(&mut Cursor::new(text.as_bytes()), text.len() as u64)
            .unwrap();
    }

    #[test]
    fn utc_and_malformed_dates() {
        assert_eq!(utc_millis("1970-01-01T00:00:00Z"), Some(0));
        assert_eq!(
            utc_millis("2026-01-01T00:00:00.12345+00:00"),
            Some(1_767_225_600_123)
        );
        assert_eq!(utc_millis("2000-02-29T00:00:00.5Z"), Some(951_782_400_500));
        assert_eq!(utc_millis("2026-02-29T00:00:00Z"), None);
        assert_eq!(utc_millis("2026-13-01T00:00:00Z"), None);
    }

    #[test]
    fn index_ignores_children_archives_and_old_threads() {
        let db = Db::open(Path::new(":memory:")).unwrap();
        let query = format!(
            "WITH threads(rollout_path,agent_role,archived,source,updated_at) AS (VALUES
                ('child',NULL,0,'subagent',strftime('%s','now')),
                ('worker','worker',0,'cli',strftime('%s','now')),
                ('hidden',NULL,1,'vscode',strftime('%s','now')),
                ('stale',NULL,0,'cli',1),
                ('parent',NULL,0,'vscode',strftime('%s','now'))) {}",
            index_sql(true)
        );
        let mut found = Vec::new();
        db.query(&query, None, |row| {
            found.push(row.text(0)?);
            Some(())
        })
        .unwrap();
        assert_eq!(found, ["parent"]);
    }

    #[test]
    fn local_paths_and_truncated_files() {
        let dir = env::temp_dir().join(format!(
            "pixelbar-agent-{}-{}",
            std::process::id(),
            SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        ));
        fs::create_dir(&dir).unwrap();
        let root = dir.canonicalize().unwrap();
        let folder = root.join("2026").join("01").join("01");
        fs::create_dir_all(&folder).unwrap();
        let name = "rollout-2026-01-01T00-00-00-abcde.jsonl";
        let file = folder.join(name);
        fs::write(&file, format!("{START}\n{DONE}\n")).unwrap();
        let raw = file.to_str().unwrap();
        let lookup = |s: &str| session_path(&root, &root, s);
        assert_eq!(lookup(raw), Some(file.clone()));
        assert_eq!(lookup(raw.trim_start_matches(r"\\?\")), Some(file.clone()));
        let alias = dir.join("alias");
        let through_alias = alias.join(file.strip_prefix(&root).unwrap());
        assert_eq!(
            session_path(&root, &alias, through_alias.to_str().unwrap()),
            Some(file.clone())
        );
        assert!(lookup(&format!(r"..\{name}")).is_none());
        assert!(lookup(&format!(r"C:\other\{name}")).is_none());
        let mut reader = Reader::default();
        reader.update(&file);
        assert_eq!(reader.pose, 2);
        fs::write(&file, format!("{START}\n")).unwrap();
        reader.update(&file);
        assert_eq!(reader.pose, 1);
        fs::remove_file(&file).unwrap();
        reader.update(&file);
        assert_eq!(reader.pose, 0);
        for path in folder.ancestors().take(4) {
            fs::remove_dir(path).unwrap();
        }
    }

    #[test]
    fn only_anchored_event_markers_count() {
        assert_eq!(event(TOOL.as_bytes()).unwrap().1, 0);
        assert!(event(format!("quoted {START}").as_bytes()).is_none());
        assert_eq!(event(START.as_bytes()).unwrap().1, 1);
        assert_eq!(event(DONE.as_bytes()).unwrap().1, 2);
        for kind in ["turn_aborted", "task_aborted", "task_failed", "turn_failed"] {
            let row = DONE.replace("task_complete", kind);
            assert_eq!(event(row.as_bytes()).unwrap().1, 3);
        }
    }

    #[test]
    fn append_with_partial_row_and_late_newline() {
        let mut reader = Reader::default();
        let text = format!("{START}\r\n{TOOL}\n{DONE}");
        read(&mut reader, &text);
        assert_eq!(reader.pose, 1);
        assert_eq!(reader.activity, reader.stamp + 1000);
        assert_eq!(reader.complete as usize, text.len() - DONE.len());
        read(&mut reader, &format!("{text}\n"));
        assert_eq!(reader.pose, 2);
        assert_eq!(reader.complete as usize, text.len() + 1);
    }

    #[test]
    fn oversized_output_does_not_hide_marker_at_block_boundary() {
        let mut reader = Reader::default();
        let mut text = format!("ignored\n{START}\n");
        text.push_str(&"x".repeat(BLOCK * 2 + 20 - START.len() - 2));
        text.push('\n');
        read(&mut reader, &text);
        assert_eq!(reader.pose, 1);
        assert_eq!(reader.complete as usize, text.len());
    }

    #[test]
    fn bounded_tail_and_recent_transition_priority() {
        let mut running = Reader::default();
        let mut done = Reader::default();
        read(&mut running, &format!("{START}\n{TOOL}\n"));
        read(&mut done, &format!("{DONE}\n"));
        assert_eq!(latest([&running, &done].into_iter(), done.stamp), 2);
        assert_eq!(
            latest([&running, &done].into_iter(), done.stamp + 18_000),
            1
        );
        assert_eq!(
            latest([&running, &done].into_iter(), running.activity + 1_800_000),
            0
        );
        let mut old = Reader::default();
        let text = format!("{START}\n{}\n", "x".repeat(MAX_SCAN as usize));
        read(&mut old, &text);
        assert_eq!(old.pose, 0);
    }
}
