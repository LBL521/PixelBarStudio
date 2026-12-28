//! Offline scheduling for transient native lyrics. Only the current page is
//! retained. A transport must acknowledge a write before it is deduplicated.
use crate::{protocol, scene};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Channel {
    Caption,
    Native,
}

/// Construct the E8 request only. This never changes the screen mode.
pub fn text_report(source: Channel, value: &str) -> Result<[u8; 64], &'static str> {
    if value.is_empty()
        || value.len() > 48
        || value.chars().any(|c| c.is_control() || c.len_utf16() != 1)
        || value
            .chars()
            .map(|c| if c.is_ascii() { 1 } else { 2 })
            .sum::<usize>()
            > 32
    {
        return Err("文字不符合 A160 单行限制");
    }
    let mut data = [0; 50];
    data[0] = if source == Channel::Native { 14 } else { 0 };
    data[1] = value.len() as u8;
    data[2..2 + value.len()].copy_from_slice(value.as_bytes());
    protocol::frame(0xe8, &data[..2 + value.len()]).map_err(|_| "文字过长")
}

#[derive(Default)]
pub struct Preview {
    entry: scene::EntryDelay,
    paused: bool,
    just_entered: bool,
    last: Option<[u8; 64]>,
    refresh_ms: u64,
}

impl Preview {
    pub fn paused(&self) -> bool {
        self.paused
    }
    pub fn screen(&mut self, expected: &[u8], observed: &[u8], now: u64) -> scene::KeyAction {
        let action = self
            .entry
            .observe((!self.paused).then_some(expected), observed, now);
        if action != scene::KeyAction::Keep {
            self.paused = action == scene::KeyAction::Yield;
            self.just_entered = !self.paused;
            self.last = None;
        }
        action
    }

    pub fn pending(&self, current: &str, now: u64) -> Result<Option<[u8; 64]>, &'static str> {
        if self.paused {
            return Ok(None);
        }
        let report = text_report(Channel::Native, current)?;
        if Some(report) == self.last && now < self.refresh_ms {
            return Ok(None);
        }
        Ok(Some(report))
    }

    pub fn confirmed(&mut self, report: [u8; 64], started: u64, finished: u64) {
        if self.paused {
            return;
        }
        self.refresh_ms = scene::refresh_at_ms(self.just_entered, started, finished);
        self.last = Some(report);
        self.just_entered = false;
    }

    /// Call when music stops or the selected track changes.
    pub fn clear_lyric(&mut self) {
        self.last = None;
        self.just_entered = false;
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    const REI: [u8; 8] = [0, 0, 0, 0, 0, 1, 2, 10];
    const OTHER: [u8; 8] = [0, 0, 0, 0, 0, 1, 1, 3];

    #[test]
    fn source_and_byte_limits() {
        let msg = "字".repeat(16);
        assert_eq!(
            &text_report(Channel::Native, &msg).unwrap()[5..8],
            &[50, 14, 48]
        );
        assert_eq!(
            &text_report(Channel::Caption, "中A").unwrap()[5..8],
            &[6, 0, 4]
        );
        for bad in ["", "a\n", "🙂", "1234567890123456789012345678901中"] {
            assert!(text_report(Channel::Native, bad).is_err());
        }
    }

    #[test]
    fn only_confirmed_pages_are_suppressed() {
        let mut sim = Preview::default();
        let first = sim.pending("A", 0).unwrap().unwrap();
        assert_eq!(sim.pending("A", 90).unwrap(), Some(first));
        sim.confirmed(first, 90, 100);
        assert_eq!(sim.pending("A", 3599).unwrap(), None);
        assert_eq!(sim.pending("A", 3600).unwrap(), Some(first));
        assert_ne!(sim.pending("B", 3600).unwrap(), Some(first));
        sim.clear_lyric();
        assert_eq!(sim.pending("A", 3601).unwrap(), Some(first));
    }

    #[test]
    fn resume_discards_superseded_lines() {
        let mut sim = Preview::default();
        assert_eq!(sim.screen(&REI, &OTHER, 5), scene::KeyAction::Yield);
        assert_eq!(sim.pending("old", 6).unwrap(), None);
        assert_eq!(sim.screen(&REI, &REI, 100), scene::KeyAction::Keep);
        assert_eq!(sim.pending("new", 200).unwrap(), None);
        assert_eq!(sim.screen(&REI, &REI, 340), scene::KeyAction::ResumeSmart);
        let new = sim.pending("new", 340).unwrap().unwrap();
        assert_eq!(&new[8..11], b"new");
        sim.confirmed(new, 340, 440);
        assert_eq!(sim.pending("new", 1589).unwrap(), None);
        assert_eq!(sim.pending("new", 1590).unwrap(), Some(new));
        assert_eq!(&sim.pending("now", 1590).unwrap().unwrap()[8..11], b"now");
    }
}
