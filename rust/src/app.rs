//! The UI sees status and preferences, never the current song or session data.
use crate::{
    device::Display,
    music::Track,
    settings::{Config, Mode},
};
use pixelbar_core::{
    lyrics::{self, NativeTrack},
    monitor::Status,
    scene::{self, Scene},
};

#[derive(Clone)]
pub struct Panel {
    pub status: Status,
    pub config: Config,
    pub note: &'static str,
    pub revision: u64,
}
impl Panel {
    pub fn new(config: Config) -> Self {
        Self {
            status: Status::default(),
            config,
            note: "正在检测设备",
            revision: 0,
        }
    }
    pub fn connected(&self) -> bool {
        self.status.connected()
    }
    pub fn tooltip(&self) -> String {
        format!(
            "{} · {}\n{}",
            self.config.mode.label(),
            self.note,
            self.status.tooltip()
        )
    }
    pub fn details(&self) -> String {
        format!(
            "{}   ·   {}\n\n{}\n\n氛围灯联动    {}\n歌词匹配        {}",
            self.config.mode.label(),
            self.note,
            self.status.details(),
            if self.config.lamp {
                format!("固定 {}%（常亮或呼吸）", self.config.level)
            } else {
                "关".into()
            },
            if self.config.online {
                "本地优先，可联网"
            } else {
                "仅本地"
            }
        )
    }
    pub fn select(&mut self, mode: Mode) {
        self.config.mode = mode;
        self.revision = self.revision.wrapping_add(1);
        self.note = "切换中…";
    }
}

#[derive(Debug, PartialEq, Eq)]
pub enum Content {
    Idle,
    Caption(String),
    Lyric(String),
}
pub struct Frame {
    pub content: Content,
    pub note: &'static str,
    pub color: [u8; 3],
}
impl Frame {
    pub fn display(&self) -> Display<'_> {
        match &self.content {
            Content::Idle => Display::Idle,
            Content::Caption(s) => Display::Caption(s),
            Content::Lyric(s) => Display::Lyric(s),
        }
    }
}

const ICE: [u8; 3] = [75, 177, 255];
const SONG: [[u8; 3]; 6] = [
    [250, 68, 150],
    [0, 224, 222],
    [255, 139, 30],
    [150, 80, 255],
    [55, 216, 109],
    [248, 66, 70],
];
const POSE: [[u8; 3]; 4] = [ICE, [145, 88, 255], [38, 227, 137], [255, 60, 86]];
const LABEL: [&str; 4] = ["待命", "工作中", "已完成", "已中止"];

#[derive(Default)]
pub struct Renderer {
    key: String,
    index: usize,
    color: [u8; 3],
    until: u64,
    caption: String,
    pages: Vec<String>,
    start: u64,
}
impl Renderer {
    fn song_color(&mut self, key: &str, line: Option<&str>, now: u64) -> [u8; 3] {
        if self.key != key || self.color == [0; 3] {
            self.key = key.to_owned();
            while SONG[self.index] == self.color {
                self.index = (self.index + 1) % SONG.len()
            }
            self.color = SONG[self.index];
            self.index = (self.index + 1) % SONG.len();
            self.until = now + 5_000;
        } else if now >= self.until {
            if let Some(line) = line {
                let s = line.to_lowercase();
                let words: [(&[&str], [u8; 3]); 4] = [
                    (&["喜欢", "爱", "love", "heart"], [255, 67, 120]),
                    (&["星", "夜", "moon", "night"], [94, 95, 255]),
                    (&["雨", "海", "rain", "ocean"], [26, 160, 255]),
                    (&["阳光", "太阳", "sun", "fire"], [255, 166, 36]),
                ];
                if let Some((_, rgb)) = words
                    .iter()
                    .find(|(tokens, _)| tokens.iter().any(|word| s.contains(word)))
                {
                    self.color = *rgb;
                    self.until = now + 8_000;
                }
            }
        }
        self.color
    }
    pub fn frame(
        &mut self,
        c: &Config,
        pose: u8,
        track: Option<&Track>,
        local: Option<&NativeTrack>,
        now: u64,
    ) -> Frame {
        let pose = usize::from(pose.min(3));
        let track = track.filter(|t| t.playing);
        let scene = match c.mode {
            Mode::Smart => scene::decide(c.priority, false, false, pose as u8, track.is_some()),
            Mode::Local => Scene::Lyrics,
            Mode::Music if track.is_some() => Scene::Lyrics,
            _ => Scene::Wallpaper,
        };
        let index = match c.mode {
            Mode::Text => Some(0),
            Mode::Codex => Some(1 + pose),
            _ if matches!(scene, Scene::Working | Scene::Done | Scene::Aborted) => Some(1 + pose),
            _ => None,
        };
        if let Some(i) = index {
            let s = &c.words[i];
            if self.caption != *s {
                self.caption.clone_from(s);
                self.pages = lyrics::split(s, 32);
                self.start = now;
            }
            let page = (now.saturating_sub(self.start) / 3000) as usize % self.pages.len().max(1);
            let content = Content::Caption(
                self.pages
                    .get(page)
                    .cloned()
                    .unwrap_or_else(|| "PixelBar".into()),
            );
            return Frame {
                content,
                color: POSE[i.saturating_sub(1)],
                note: if i == 0 { "文字分页" } else { LABEL[i - 1] },
            };
        }
        self.caption.clear();
        if scene == Scene::Lyrics {
            let (key, cue, fallback) = if let Some(t) = track {
                (
                    t.key.as_str(),
                    t.lyrics
                        .as_ref()
                        .and_then(|l| l.page(t.position_ms, t.duration_ms, c.language(), true)),
                    if t.name.is_empty() {
                        t.artist.as_str()
                    } else {
                        t.name.as_str()
                    },
                )
            } else {
                (
                    "local",
                    local.and_then(|l| l.page(now as i64, 0, c.language(), true)),
                    "LRC",
                )
            };
            let line = cue.map(|p| p.display).filter(|s| !s.is_empty());
            let color = self.song_color(key, line, now);
            let (s, note) = if let Some(s) = line {
                (s, "逐句歌词")
            } else {
                (fallback, "等待歌词，显示标题")
            };
            let mut text = lyrics::fit(s);
            if text.trim().is_empty() {
                text = "Music".into()
            }
            return Frame {
                content: Content::Lyric(text),
                color,
                note,
            };
        }
        Frame {
            content: Content::Idle,
            color: ICE,
            note: if c.mode == Mode::Music {
                "等待网易云播放"
            } else {
                "待机图案 2 / 10"
            },
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn task_priorities_and_custom_pages() {
        let mut r = Renderer::default();
        let mut c = Config {
            mode: Mode::Smart,
            ..Config::default()
        };
        assert_eq!(r.frame(&c, 0, None, None, 0).content, Content::Idle);
        for p in 1..=3 {
            assert_eq!(
                r.frame(&c, p, None, None, 1).content,
                Content::Caption(c.words[1 + p as usize].clone())
            );
        }
        c.mode = Mode::Codex;
        assert_eq!(
            r.frame(&c, 0, None, None, 5).content,
            Content::Caption(c.words[1].clone())
        );
        c.mode = Mode::Text;
        c.words[0] = "甲".repeat(16) + &"乙".repeat(16);
        assert_ne!(
            r.frame(&c, 0, None, None, 50).content,
            r.frame(&c, 0, None, None, 3050).content
        );
    }
    #[test]
    fn track_change_is_visible_even_after_lyric_color() {
        let mut r = Renderer::default();
        let a = r.song_color("a", Some("海"), 0);
        assert_eq!(r.song_color("a", Some("海"), 4900), a);
        let b = r.song_color("a", Some("海"), 5000);
        assert_ne!(a, b);
        let c = r.song_color("b", Some("海"), 5100);
        assert_ne!(b, c);
        assert_ne!(c, r.song_color("c", None, 5200));
    }
    #[test]
    fn playback_seek_task_priority_and_pause_choose_current_frame() {
        let mut r = Renderer::default();
        let mut c = Config {
            mode: Mode::Smart,
            ..Config::default()
        };
        let mut song = Track {
            name: "Demo".into(),
            artist: "Band".into(),
            key: "1".into(),
            playing: true,
            position_ms: 0,
            duration_ms: 10000,
            lyrics: None,
        };
        let first = r.frame(&c, 1, Some(&song), None, 0);
        assert_eq!(first.content, Content::Lyric("Demo".into()));
        song.lyrics = Some(std::sync::Arc::new(NativeTrack::new(
            &[(1000, "one", ""), (4000, "two", "")],
            32,
        )));
        song.position_ms = 5000;
        assert_eq!(
            r.frame(&c, 1, Some(&song), None, 1).content,
            Content::Lyric("two".into())
        );
        song.position_ms = 2000;
        assert_eq!(
            r.frame(&c, 1, Some(&song), None, 2).content,
            Content::Lyric("one".into())
        );
        c.priority = 1;
        assert_eq!(
            r.frame(&c, 1, Some(&song), None, 3).content,
            Content::Caption(c.words[2].clone())
        );
        song.playing = false;
        assert_eq!(r.frame(&c, 0, Some(&song), None, 4).content, Content::Idle);
    }
    #[test]
    fn timed_local_translation_and_fallback() {
        let mut r = Renderer::default();
        let c = Config {
            mode: Mode::Local,
            translation: true,
            ..Config::default()
        };
        let l = NativeTrack::new(&[(500, "first", "译文"), (3000, "second", "")], 32);
        assert_eq!(
            r.frame(&c, 0, None, Some(&l), 2000).content,
            Content::Lyric("译文".into())
        );
        assert_eq!(
            r.frame(&c, 0, None, Some(&l), 3200).content,
            Content::Lyric("second".into())
        );
    }
}
