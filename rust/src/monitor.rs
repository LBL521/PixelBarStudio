//! A read is either a complete A160 snapshot or an error. Never mix old and new fields.
use std::time::Duration;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Fault {
    Missing,
    Multiple,
    Mismatch,
    Busy,
    Timeout,
    Io,
    Invalid,
}

impl Fault {
    pub fn message(self) -> &'static str {
        match self {
            Self::Missing => "等待 USB 连接",
            Self::Multiple => "检测到多个控制接口，请只连接一台 A160",
            Self::Mismatch => "设备型号或 HID 规格不符",
            Self::Busy => "接口忙或无访问权限",
            Self::Timeout => "设备响应超时",
            Self::Io => "USB 通信中断",
            Self::Invalid => "设备返回了无法识别的数据",
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Snapshot {
    mode: u8,
    category: u8,
    slot: u8,
    overlay: Option<bool>,
    lamp_on: bool,
    effect: u8,
    brightness: u8,
    rgb: [u8; 3],
    volume: u8,
}

impl Snapshot {
    pub fn parse(screen: &[u8], lamp: &[u8], volume: &[u8]) -> Result<Self, Fault> {
        if screen.len() < 9
            || !matches!(screen[5], 1 | 2)
            || lamp.len() < 44
            || lamp[0] != 0x20
            || !(1..=6).contains(&lamp[1])
            || lamp[38] != 7
            || lamp[41] > 1
            || !matches!(volume, [16, 0..=16])
        {
            return Err(Fault::Invalid);
        }
        // There are six effect banks. An inactive bank may contain sentinel values.
        let bank = 2 + 6 * usize::from(lamp[1] - 1);
        if lamp[bank] != lamp[1] || lamp[bank + 4] > 100 {
            return Err(Fault::Invalid);
        }
        Ok(Self {
            mode: screen[5],
            category: screen[6],
            slot: screen[7],
            overlay: match screen.get(9..12) {
                Some([0, _, _]) => Some(false),
                Some([1, _, _]) => Some(true),
                _ => None,
            },
            lamp_on: lamp[41] == 1,
            effect: lamp[1],
            brightness: lamp[bank + 4],
            rgb: [lamp[bank + 1], lamp[bank + 2], lamp[bank + 3]],
            volume: volume[1],
        })
    }

    fn display(self) -> String {
        match (self.mode, self.category) {
            (2, _) => "自定义文字".into(),
            (1, 0) => "时钟".into(),
            (1, 8) => "频谱".into(),
            _ => format!("图案 {} / {}", self.category, self.slot),
        }
    }

    fn light(self) -> String {
        if !self.lamp_on {
            return "已关闭".into();
        }
        let label = ["呼吸", "潮汐", "常亮", "波纹", "流光", "动态"][usize::from(self.effect - 1)];
        let mut description = format!("{} {}%", label, self.brightness);
        if matches!(self.effect, 1 | 3) {
            let [r, g, b] = self.rgb;
            description.push_str(&format!("  #{r:02X}{g:02X}{b:02X}"));
        }
        description
    }
}

#[derive(Default, Clone, Debug)]
pub struct Status {
    current: Option<Result<Snapshot, Fault>>,
    failures: u8,
    recoveries: u32,
    attempts: u64,
    successes: u64,
    seen: bool,
}

impl Status {
    /// Called after an entire transaction, outside the UI thread.
    pub fn record(&mut self, sample: Result<Snapshot, Fault>) {
        self.attempts = self.attempts.saturating_add(1);
        if sample.is_ok() {
            self.successes = self.successes.saturating_add(1);
            if self.seen && self.failures > 0 {
                self.recoveries = self.recoveries.saturating_add(1);
            }
            self.seen = true;
            self.failures = 0;
        } else {
            self.failures = self.failures.saturating_add(1);
        }
        self.current = Some(sample);
    }

    pub fn connected(&self) -> bool {
        matches!(self.current, Some(Ok(_)))
    }

    pub fn delay(&self) -> Duration {
        Duration::from_secs(match self.current {
            None => 0,
            Some(Ok(_)) => 5,
            Some(Err(Fault::Missing)) => 3,
            Some(Err(Fault::Multiple | Fault::Mismatch)) => 10,
            Some(Err(_)) => (2u64 << self.failures.saturating_sub(1).min(4)).min(30),
        })
    }

    pub fn tooltip(&self) -> String {
        match self.current {
            None => "PixelBar Rust · 正在检测 A160".into(),
            Some(Ok(s)) => format!(
                "A160 · {} · {} · 音量 {}/16",
                s.display(),
                s.light(),
                s.volume
            ),
            Some(Err(f)) => format!(
                "A160 · {} · 每 {} 秒重试",
                f.message(),
                self.delay().as_secs()
            ),
        }
    }

    pub fn counts(&self) -> (u64, u64, u32) {
        (self.attempts, self.successes, self.recoveries)
    }

    pub fn details(&self) -> String {
        let first = match self.current {
            None => "正在检测 A160 控制接口…".to_owned(),
            Some(Ok(s)) => {
                let overlay = match s.overlay {
                    Some(true) => "已开启",
                    Some(false) => "已关闭",
                    None => "设备未报告",
                };
                format!("A160  ·  USB 已连接\n\n底层显示    {}\n歌词通道    {}\n氛围灯        {}\n硬件音量    {} / 16",s.display(),overlay,s.light(),s.volume)
            }
            Some(Err(f)) => format!(
                "A160  ·  {}\n\n当前读数不可用，每 {} 秒自动重试。",
                f.message(),
                self.delay().as_secs()
            ),
        };
        format!(
            "{first}\n\n读取成功    {} / {} 次\n通信恢复    {} 次\n仅读取状态，不更改音箱设置。",
            self.successes, self.attempts, self.recoveries
        )
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    const SCREEN: [u8; 12] = [0, 240, 180, 200, 0, 1, 2, 10, 255, 1, 0, 1];
    fn lamp() -> [u8; 44] {
        let mut data = [0; 44];
        data[0] = 32;
        data[1] = 3;
        data[14..20].copy_from_slice(&[3, 67, 235, 145, 100, 255]);
        data[38] = 7;
        data[41] = 1;
        data
    }
    fn sample() -> Result<Snapshot, Fault> {
        Snapshot::parse(&SCREEN, &lamp(), &[16, 14])
    }

    #[test]
    fn legacy_and_extended_replies() {
        let mut state = Status::default();
        state.record(sample());
        let d = state.details();
        for field in [
            "USB 已连接",
            "2 / 10",
            "已开启",
            "常亮 100%",
            "#43EB91",
            "14 / 16",
        ] {
            assert!(d.contains(field));
        }
        let mut off = lamp();
        off[41] = 0;
        let s = Snapshot::parse(&SCREEN[..9], &off, &[16, 0]).unwrap();
        assert_eq!(s.overlay, None);
        assert_eq!(s.light(), "已关闭");
    }
    #[test]
    fn check_lengths_and_selected_bank_before_indexing() {
        for n in 0..9 {
            assert_eq!(
                Snapshot::parse(&SCREEN[..n], &lamp(), &[16, 16]),
                Err(Fault::Invalid)
            );
        }
        for n in 0..44 {
            assert_eq!(
                Snapshot::parse(&SCREEN, &lamp()[..n], &[16, 16]),
                Err(Fault::Invalid)
            );
        }
        for (idx, b) in [
            (0, 0),
            (1, 0),
            (1, 7),
            (1, 255),
            (14, 2),
            (18, 255),
            (38, 1),
            (41, 2),
        ] {
            let mut bad = lamp();
            bad[idx] = b;
            assert_eq!(
                Snapshot::parse(&SCREEN, &bad, &[16, 14]),
                Err(Fault::Invalid)
            );
        }
        for bad in [&[][..], &[16], &[16, 17], &[0, 10], &[16, 10, 1]] {
            assert_eq!(Snapshot::parse(&SCREEN, &lamp(), bad), Err(Fault::Invalid));
        }
    }
    #[test]
    fn errors_hide_old_values_and_retry_recovers() {
        let mut state = Status::default();
        state.record(Err(Fault::Missing));
        assert_eq!(state.delay().as_secs(), 3);
        state.record(sample());
        assert!(state.connected());
        assert_eq!(state.recoveries, 0);
        for fault in [
            Fault::Missing,
            Fault::Io,
            Fault::Timeout,
            Fault::Busy,
            Fault::Invalid,
            Fault::Multiple,
            Fault::Mismatch,
        ] {
            state.record(Err(fault));
            assert!(!state.connected());
            assert!(!state.details().contains("14 / 16"));
            assert!(!state.tooltip().contains("2 / 10"));
        }
        state.record(sample());
        assert_eq!(state.recoveries, 1);
        assert_eq!(state.delay().as_secs(), 5);
    }
    #[test]
    fn repeated_timeouts_back_off_and_reset() {
        let mut state = Status::default();
        for secs in [2, 4, 8, 16, 30, 30] {
            state.record(Err(Fault::Timeout));
            assert_eq!(state.delay().as_secs(), secs);
        }
        for _ in 0..300 {
            state.record(Err(Fault::Io));
        }
        assert_eq!(state.delay().as_secs(), 30);
        state.record(sample());
        state.record(Err(Fault::Busy));
        assert_eq!(state.delay().as_secs(), 2);
    }
}
