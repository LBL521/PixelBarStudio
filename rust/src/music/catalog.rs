//! Match only CloudMusic's reported title/artist. An older row can provide a
//! recording ID but never a playback position.
use super::{sqlite::Db, Snapshot};
use serde_json::Value;
use std::{env, fs::File, io::Read, path::PathBuf};

#[derive(Clone, Copy, Default)]
pub(super) struct Recording {
    pub id: i64,
    pub duration: i64,
    pub started: i64,
}

fn artists(input: &str) -> String {
    input
        .split(['/', '、', ',', '，', '&', ';', '；'])
        .map(str::trim)
        .collect::<Vec<_>>()
        .join("/")
        .to_lowercase()
}

fn match_row(song: &Snapshot, json: &str, latest: bool) -> Option<Recording> {
    let record: Value = serde_json::from_str(json).ok()?;
    let id = record["id"].as_i64()?;
    if id <= 0 || record["name"].as_str()?.trim().to_lowercase() != song.name.trim().to_lowercase()
    {
        return None;
    }
    let reported = artists(&song.artist);
    if reported.is_empty() {
        if !latest {
            return None;
        }
    } else {
        let credited = record["artists"]
            .as_array()
            .or_else(|| record["ar"].as_array())?;
        let names: Vec<_> = credited.iter().filter_map(|a| a["name"].as_str()).collect();
        // On collaborations CloudMusic may publish just the first artist.
        if artists(&names.join("/")) != reported
            && (names.len() < 2 || artists(names[0]) != reported)
        {
            return None;
        }
    }
    let duration = record["duration"]
        .as_i64()
        .or_else(|| record["dt"].as_i64())
        .unwrap_or(0)
        .max(0);
    Some(Recording {
        id,
        duration,
        started: 0,
    })
}

fn older(db: &Db, song: &Snapshot, table: &'static str) -> Option<Recording> {
    let title = serde_json::to_string(song.name.trim()).ok()?;
    let query =
        format!("SELECT jsonStr FROM {table} WHERE instr(lower(jsonStr), lower(?1)) > 0 LIMIT 65");
    let mut result: Option<Recording> = None;
    let mut count = 0;
    db.query(&query, Some(&title), |row| {
        count += 1;
        if count > 64 {
            return None;
        }
        if let Some(hit) = match_row(song, &row.text(0)?, false) {
            if result.is_some_and(|previous| previous.id != hit.id) {
                return None;
            }
            result = Some(hit);
        }
        Some(())
    })?;
    result
}

pub(super) fn find(song: &Snapshot, include_older: bool) -> Option<Recording> {
    let path =
        PathBuf::from(env::var_os("LOCALAPPDATA")?).join(r"NetEase\CloudMusic\Library\webdb.dat");
    let db = Db::open(&path)?;
    let mut result = None;
    db.query(
        "SELECT playtime,jsonStr FROM historyTracks ORDER BY playtime DESC LIMIT 1",
        None,
        |row| {
            if let Some(mut hit) = match_row(song, &row.text(1)?, true) {
                hit.started = row.i64(0).max(0);
                result = Some(hit);
            }
            Some(())
        },
    );
    if result.is_some() || !include_older || song.artist.is_empty() {
        return result;
    }
    older(&db, song, "historyTracks").or_else(|| older(&db, song, "dbTrack"))
}

fn file_name(name: &str, artist: &str) -> Option<String> {
    let stem = if artist.is_empty() {
        name.to_owned()
    } else {
        format!("{artist} - {name}")
    };
    if stem
        .chars()
        .any(|c| c.is_control() || r#"<>:"/\|?*"#.contains(c))
        || stem.encode_utf16().count() > 251
        || stem.trim().is_empty()
    {
        return None;
    }
    let device = stem.split('.').next()?.trim_end().to_uppercase();
    if matches!(
        device.as_str(),
        "CON" | "NUL" | "AUX" | "PRN" | "CONIN$" | "CONOUT$"
    ) || (device.starts_with("COM") || device.starts_with("LPT"))
        && device.chars().count() == 4
        && device.ends_with(|c: char| c.is_numeric())
    {
        return None;
    }
    Some(format!("{stem}.lrc"))
}

pub(super) fn local(id: i64, name: &str, artist: &str) -> Option<String> {
    let dir = PathBuf::from(env::var_os("LOCALAPPDATA")?).join(r"PixelBarPocket\lyrics");
    let names = [
        (id > 0).then(|| format!("{id}.lrc")),
        file_name(name, artist),
    ];
    for filename in names.into_iter().flatten() {
        let path = dir.join(filename);
        let Ok(info) = path.symlink_metadata() else {
            continue;
        };
        if !info.is_file() || info.len() > super::LIMIT as u64 {
            continue;
        }
        let Ok(file) = File::open(path) else { continue };
        let mut text = String::new();
        if file
            .take(super::LIMIT as u64 + 1)
            .read_to_string(&mut text)
            .is_ok()
            && text.len() <= super::LIMIT
        {
            return Some(text);
        }
    }
    None
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn titles_require_credits_except_latest_uncredited() {
        let row = r#"{"id":4242,"name":"  Demo ","artists":[{"name":"A"},{"name":"B"}],"duration":12345}"#;
        let mut song = Snapshot {
            name: "DEMO".into(),
            ..Snapshot::default()
        };
        assert!(match_row(&song, row, false).is_none());
        assert_eq!(match_row(&song, row, true).unwrap().id, 4242);
        for artist in ["a", "A & b", "a 、 b"] {
            song.artist = artist.into();
            assert_eq!(match_row(&song, row, false).unwrap().duration, 12345);
        }
        song.artist = "B".into();
        assert!(match_row(&song, row, true).is_none());
    }

    #[test]
    fn local_metadata_cannot_name_paths_devices_or_streams() {
        for name in [
            r"..\other",
            r"D:\data",
            "track:stream",
            "COM1",
            "con.title",
            "a/b",
        ] {
            assert!(file_name(name, "").is_none());
        }
        assert_eq!(file_name("测试", "A").as_deref(), Some("A - 测试.lrc"));
    }
}
