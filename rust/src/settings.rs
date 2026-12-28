//! Read 2.2 preferences as defaults. Never write them. Mode is session-only.
use pixelbar_core::{
    lrc,
    lyrics::{self, Language, NativeTrack},
};
use serde_json::{json, Value};
use std::{
    fs::{self, File},
    io::Read,
    path::{Path, PathBuf},
    time::Duration,
};

#[derive(Default, Clone, Copy, PartialEq, Eq, Debug)]
pub enum Mode {
    #[default]
    Monitor,
    Smart,
    Music,
    Codex,
    Text,
    Local,
}
impl Mode {
    pub fn label(self) -> &'static str {
        match self {
            Self::Monitor => "只读监视",
            Self::Smart => "智能场景",
            Self::Music => "网易云歌词",
            Self::Codex => "Codex 联动",
            Self::Text => "自定义文字",
            Self::Local => "本地 LRC",
        }
    }
}
#[derive(Clone, Debug)]
pub struct Config {
    pub mode: Mode,
    pub words: [String; 5],
    pub level: u8,
    pub lamp: bool,
    pub online: bool,
    pub translation: bool,
    pub priority: u8,
}
impl Default for Config {
    fn default() -> Self {
        Self {
            mode: Mode::Monitor,
            words: ["PixelBar Studio", "随时待命", "工作中", "已完成", "已中止"].map(str::to_owned),
            level: 100,
            lamp: true,
            online: false,
            translation: false,
            priority: 0,
        }
    }
}
pub fn valid(s: &str) -> bool {
    s.encode_utf16().count() <= 256 && !lyrics::split(s, 32).is_empty()
}
fn root() -> Option<PathBuf> {
    std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .filter(|p| p.is_absolute())
        .map(|p| p.join("PixelBarPocket"))
}
fn read(path: &Path, max: u64) -> Option<String> {
    let f = File::open(path).ok()?;
    if !f.metadata().ok()?.is_file() {
        return None;
    }
    let mut s = String::new();
    f.take(max + 1).read_to_string(&mut s).ok()?;
    if s.len() as u64 > max {
        return None;
    }
    Some(s.trim_start_matches('\u{feff}').to_owned())
}
impl Config {
    fn from_dir(dir: &Path) -> Self {
        let mut c = Self::default();
        let file = |name: &str| read(&dir.join(name), 16384).unwrap_or_default();
        let prefs = |name: &str| serde_json::from_str::<Value>(&file(name)).unwrap_or_default();
        for (out, s) in c.words.iter_mut().zip(file("captions.txt").lines().skip(3)) {
            if valid(s) {
                *out = s.to_owned()
            }
        }
        let scenes = file("scenes.txt");
        let mut lines = scenes.lines();
        c.priority = lines
            .next()
            .and_then(|s| s.parse().ok())
            .filter(|&n| n <= 4)
            .unwrap_or(0);
        c.lamp = lines.nth(1) != Some("0");
        let old = prefs("lights.json");
        let v = prefs("rust-alpha3.json");
        if let Some(a) = v["words"].as_array() {
            for (out, s) in c.words.iter_mut().zip(a) {
                if let Some(s) = s.as_str().filter(|s| valid(s)) {
                    *out = s.to_owned()
                }
            }
        }
        c.level = v["level"]
            .as_u64()
            .or_else(|| old["Fixed"].as_u64())
            .filter(|n| (20..=100).contains(n))
            .unwrap_or(100) as u8;
        c.lamp = v["lamp"].as_bool().unwrap_or(c.lamp);
        c.online = v["online"].as_bool().unwrap_or(false);
        c.translation = v["translation"].as_bool().unwrap_or(false);
        c
    }
    pub fn save(&self) -> std::io::Result<()> {
        let dir = root().ok_or_else(|| std::io::Error::other("LOCALAPPDATA"))?;
        fs::create_dir_all(&dir)?;
        let value = json!({"words":self.words,"level":self.level,"lamp":self.lamp,"translation":self.translation,"online":self.online});
        let file = dir.join("rust-alpha3.tmp");
        fs::write(&file, serde_json::to_vec_pretty(&value)?)?;
        fs::rename(file, dir.join("rust-alpha3.json"))
    }
    pub fn language(&self) -> Language {
        if self.translation {
            Language::Translation
        } else {
            Language::Original
        }
    }
}

type Options = (Config, Option<NativeTrack>, Option<Duration>);
pub fn load() -> Config {
    root().map(|p| Config::from_dir(&p)).unwrap_or_default()
}
pub fn parse(args: Vec<String>) -> Result<Options, &'static str> {
    parse_with(load(), args)
}
fn parse_with(mut c: Config, args: Vec<String>) -> Result<Options, &'static str> {
    let mut args = args.into_iter();
    let mut local = None;
    let mut stop = None;
    while let Some(opt) = args.next() {
        let mut value = || args.next().ok_or("缺少参数值");
        let mode = match opt.as_str() {
            "--smart" => Mode::Smart,
            "--music" => Mode::Music,
            "--codex" => Mode::Codex,
            "--text" => {
                let text = value()?;
                if !valid(&text) {
                    return Err("请输入可显示的文字，最多 256 个字符。");
                }
                c.words[0] = text;
                Mode::Text
            }
            "--lrc" => {
                let input = read(Path::new(&value()?), 1 << 20)
                    .ok_or("请指定不超过 1 MiB 的 UTF-8 LRC 文件。")?;
                local = Some(lrc::track(&input, 32)?);
                Mode::Local
            }
            "--offline" => {
                c.online = false;
                continue;
            }
            "--online" => {
                c.online = true;
                continue;
            }
            "--translation" => {
                c.translation = true;
                continue;
            }
            "--no-lights" => {
                c.lamp = false;
                continue;
            }
            "--brightness" => {
                c.level = value()?
                    .parse()
                    .ok()
                    .filter(|n| (20..=100).contains(n))
                    .ok_or("氛围灯亮度应为 20 到 100")?;
                c.lamp = true;
                continue;
            }
            "--for-seconds" => {
                let n = value()?
                    .parse()
                    .ok()
                    .filter(|n| (1..=3600).contains(n))
                    .ok_or("运行时长应在 1 到 3600 秒之间")?;
                stop = Some(Duration::from_secs(n));
                continue;
            }
            _ => return Err("可选模式有 --smart、--music、--codex、--text 文字、--lrc 文件。"),
        };
        if c.mode != Mode::Monitor {
            return Err("一次只能选一个显示模式");
        }
        c.mode = mode;
    }
    Ok((c, local, stop))
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn safe_defaults_and_bad_inputs() {
        let parse = |s: &str| {
            parse_with(
                Config::default(),
                s.split_whitespace().map(str::to_owned).collect(),
            )
        };
        let (c, _, _) = parse("").unwrap();
        assert_eq!(c.mode, Mode::Monitor);
        assert!(!c.online);
        for s in [
            "--smart --music",
            "--brightness 0",
            "--for-seconds 0",
            "--text",
            "--text 🐰",
            "--codex --lrc",
        ] {
            assert!(parse(s).is_err(), "{s}")
        }
        let (c, _, stop) = parse("--text 你好 --offline --brightness 85 --for-seconds 7").unwrap();
        assert_eq!(c.words[0], "你好");
        assert_eq!(c.level, 85);
        assert_eq!(stop.unwrap().as_secs(), 7);
    }
    #[test]
    fn migration_does_not_arm_control_or_network() {
        let dir = std::env::temp_dir().join(format!("pixelbar-prefs-{}", std::process::id()));
        fs::create_dir(&dir).unwrap();
        fs::write(
            dir.join("captions.txt"),
            "auto\n0\n1\nhello\nidle\nbusy\ndone\nstop",
        )
        .unwrap();
        fs::write(dir.join("scenes.txt"), "1\n2\n0\nhi\n4").unwrap();
        fs::write(dir.join("lights.json"), r#"{"Fixed":65}"#).unwrap();
        fs::write(
            dir.join("rust-alpha3.json"),
            r#"{"words":["custom",""],"mode":"smart"}"#,
        )
        .unwrap();
        let c = Config::from_dir(&dir);
        assert_eq!(
            (c.priority, c.level, c.mode, c.online, c.lamp),
            (1, 65, Mode::Monitor, false, false)
        );
        assert_eq!(c.words, ["custom", "idle", "busy", "done", "stop"]);
        for name in [
            "captions.txt",
            "lights.json",
            "scenes.txt",
            "rust-alpha3.json",
        ] {
            fs::remove_file(dir.join(name)).unwrap()
        }
        fs::remove_dir(dir).unwrap()
    }
}
