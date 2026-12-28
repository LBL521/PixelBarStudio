//! Own only the values this process has seen and changed. The USB interface is
//! reopened on each poll. A failed write can have reached the A160, so compare
//! both sides of that one write before retrying or rolling it back.
use super::{
    hid::{valid_address, Command, Device, Session},
    transaction,
};
use pixelbar_core::{
    monitor::Fault,
    preview::{text_report, Channel},
    scene,
};
use std::time::{Duration, Instant};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Display<'a> {
    Caption(&'a str),
    Lyric(&'a str),
    Idle,
    Observe,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Outcome {
    Synced,
    Yielded,
    Entry,
    Other,
}

const IDLE: [u8; 3] = [1, 2, 10];
const CAPTION: [u8; 3] = [2, 0, 1];
const NATIVE: [u8; 3] = [1, 0, 1];
type Light = ([u8; 3], u8);

#[derive(Debug)]
struct Held {
    original: Vec<u8>,
    expected: Vec<u8>,
    pending: Option<Vec<u8>>,
}
impl Held {
    fn new(raw: Vec<u8>) -> Self {
        Self {
            original: raw.clone(),
            expected: raw,
            pending: None,
        }
    }
    fn accept(&mut self, observed: &[u8]) -> bool {
        if self.pending.as_deref() == Some(observed) {
            self.confirm();
        } else if self.expected == observed {
            self.pending = None;
        } else {
            return false;
        }
        true
    }
    fn confirm(&mut self) {
        if let Some(target) = self.pending.take() {
            self.expected = target;
        }
    }
    fn verify(&mut self, observed: &[u8]) -> Result<(), Fault> {
        if self.pending.as_deref() != Some(observed) {
            return Err(Fault::Invalid);
        }
        self.confirm();
        Ok(())
    }
}

fn screen(dev: &mut impl Device) -> Result<Vec<u8>, Fault> {
    let mut raw = dev.request(Command::Screen)?;
    if raw.len() < 9 || !matches!(raw[5], 1 | 2) {
        return Err(Fault::Invalid);
    }
    raw[0] = 0; // The leading status byte is not part of the stored settings.
    Ok(raw)
}
fn text(dev: &mut impl Device, channel: u8) -> Result<Vec<u8>, Fault> {
    decode_text(&dev.request(Command::Text(channel))?, channel)
}
fn decode_text(reply: &[u8], channel: u8) -> Result<Vec<u8>, Fault> {
    if reply.len() < 4 || reply[0] != channel || reply[3] > 48 || (channel == 14 && reply[2] < 48) {
        return Err(Fault::Invalid);
    }
    Ok(reply
        .get(4..4 + usize::from(reply[3]))
        .ok_or(Fault::Invalid)?
        .to_vec())
}
fn write_text(
    dev: &mut impl Device,
    channel: u8,
    held: &mut Held,
    line: &[u8],
) -> Result<(), Fault> {
    held.pending = Some(line.to_vec());
    if dev.request(Command::WriteText(channel, line))? != [1] {
        return Err(Fault::Invalid);
    }
    if channel == 0 {
        dev.settle(60);
        held.verify(&text(dev, 0)?)
    } else {
        // Native cues expire, so a valid ACK can be followed by an empty E7.
        held.confirm();
        Ok(())
    }
}

// The A160 reports the base picture and the transient lyric overlay together.
struct Panel {
    settings: Held,
    caption: Held,
    cue: Option<Held>,
    used_cue: bool,
    refresh: Option<Instant>,
    check_text: Instant,
}
impl Panel {
    fn new(dev: &mut impl Device, observed: Vec<u8>) -> Result<Self, Fault> {
        if !valid_address(&observed[5..8]) {
            return Err(Fault::Invalid);
        }
        // Preserve an existing line before changing any display settings. A
        // legacy screen or a short native text bank uses ordinary captions.
        let cue = if observed.len() == 12 && matches!(observed[9..], [0..=1, 0, 0..=4]) {
            let reply = dev.request(Command::Text(14))?;
            if matches!(reply.as_slice(), [14, _, 0..=47, _, ..]) {
                None
            } else {
                Some(Held::new(decode_text(&reply, 14)?))
            }
        } else {
            None
        };
        Ok(Self {
            settings: Held::new(observed),
            caption: Held::new(text(dev, 0)?),
            cue,
            used_cue: false,
            refresh: None,
            check_text: Instant::now() + Duration::from_secs(3),
        })
    }
    fn set(&mut self, dev: &mut impl Device, overlay: bool, value: [u8; 3]) -> Result<(), Fault> {
        let mut next = self.settings.expected.clone();
        let offset = if overlay { 9 } else { 5 };
        let field = next.get_mut(offset..offset + 3).ok_or(Fault::Invalid)?;
        if field == value {
            return Ok(());
        }
        field.copy_from_slice(&value);
        let rgb = [next[1], next[2], next[3]];
        let command = if overlay {
            Command::Overlay(rgb, value)
        } else {
            Command::Select(rgb, value)
        };
        self.settings.pending = Some(next);
        dev.request(command)?;
        dev.settle(if overlay {
            110
        } else if value[0] == 1 {
            370
        } else {
            95
        });
        self.settings.verify(&screen(dev)?)
    }
    fn due(&self, display: Display<'_>) -> bool {
        if self.caption.pending.is_some()
            || (matches!(display, Display::Caption(_)) && self.check_text <= Instant::now())
        {
            return true;
        }
        let current = &self.settings.expected[5..8];
        match display {
            Display::Observe => false,
            Display::Idle => self.refresh.is_some() || current != IDLE,
            Display::Lyric(line) if self.cue.is_some() => {
                self.refresh.is_none_or(|when| Instant::now() >= when)
                    || self
                        .cue
                        .as_ref()
                        .is_none_or(|held| held.expected != line.as_bytes())
            }
            Display::Caption(line) | Display::Lyric(line) => {
                self.refresh.is_some()
                    || current != CAPTION
                    || self.caption.expected != line.as_bytes()
            }
        }
    }
    fn check(&mut self, dev: &mut impl Device) -> Result<bool, Fault> {
        if !self.caption.accept(&text(dev, 0)?) {
            return Ok(false);
        }
        self.check_text = Instant::now() + Duration::from_secs(3);
        if let Some(held) = self.cue.as_mut() {
            let value = text(dev, 14)?;
            if value.is_empty() {
                // This channel can read empty after expiry or a lost ACK.
                // Retain the backed-up cue and the established renewal period.
                held.expected.clear();
                held.pending = None;
            } else if !held.accept(&value) {
                return Ok(false);
            }
        }
        Ok(true)
    }
    fn lyric(&mut self, dev: &mut impl Device, line: &str) -> Result<(), Fault> {
        let start = Instant::now();
        self.used_cue = true;
        self.set(dev, true, NATIVE)?;
        let held = self.cue.as_mut().ok_or(Fault::Invalid)?;
        if self.refresh.is_some_and(|when| when > start) && held.expected == line.as_bytes() {
            return Ok(());
        }
        write_text(dev, 14, held, line.as_bytes())?;
        let elapsed = start.elapsed().as_millis() as u64;
        self.refresh = Some(
            start + Duration::from_millis(scene::refresh_at_ms(self.refresh.is_none(), 0, elapsed)),
        );
        Ok(())
    }
    fn end_lyrics(&mut self, dev: &mut impl Device, release: bool) -> Result<(), Fault> {
        if !self.used_cue {
            return Ok(());
        }
        let Some(held) = self.cue.as_mut() else {
            return Ok(());
        };
        // Do not replay a stale track when returning to a task or wallpaper.
        // Restore the original channel only when giving up the display.
        let saved = if release {
            held.original.clone()
        } else {
            Vec::new()
        };
        if held.expected != saved {
            write_text(dev, 14, held, &saved)?;
        }
        let old = &self.settings.original;
        self.set(dev, true, [old[9], old[10], old[11]])?;
        self.refresh = None;
        Ok(())
    }
    fn display(&mut self, dev: &mut impl Device, display: Display<'_>) -> Result<(), Fault> {
        if let Display::Lyric(line) = display {
            if self.cue.is_some() {
                return self.lyric(dev, line);
            }
        }
        self.end_lyrics(dev, false)?;
        match display {
            Display::Idle => self.set(dev, false, IDLE),
            Display::Caption(line) | Display::Lyric(line) => {
                self.set(dev, false, CAPTION)?;
                if self.caption.expected != line.as_bytes() {
                    write_text(dev, 0, &mut self.caption, line.as_bytes())?;
                    if screen(dev)? != self.settings.expected {
                        return Err(Fault::Invalid);
                    }
                }
                Ok(())
            }
            Display::Observe => Ok(()),
        }
    }
    fn restore(&mut self, dev: &mut impl Device) -> Result<(), Fault> {
        self.end_lyrics(dev, true)?;
        if self.caption.expected != self.caption.original {
            let saved = self.caption.original.clone();
            write_text(dev, 0, &mut self.caption, &saved)?;
            if screen(dev)? != self.settings.expected {
                return Err(Fault::Invalid);
            }
        }
        let old = &self.settings.original;
        self.set(dev, false, [old[5], old[6], old[7]])
    }
    // Never re-select the old preset on a key press. Only clean up our transient
    // overlay if the new picture kept the same tint and overlay settings.
    fn moved(&mut self, dev: &mut impl Device, observed: Vec<u8>) -> Result<(), Fault> {
        let last = &self.settings.expected;
        if self.used_cue
            && observed[5] == 1
            && scene::moved(last, &observed)
            && last[1..5] == observed[1..5]
            && last[8..] == observed[8..]
            && self.check(dev)?
        {
            self.settings.expected = observed;
            self.end_lyrics(dev, true)?;
        }
        Ok(())
    }
}

fn lamp(dev: &mut impl Device) -> Result<Vec<u8>, Fault> {
    let mut raw = dev.request(Command::Lamp)?;
    if raw.len() < 44 || raw[0] != 0x20 || !(1..=6).contains(&raw[1]) || raw[38] != 7 || raw[41] > 1
    {
        return Err(Fault::Invalid);
    }
    raw.truncate(42); // Ignore the two trailing status bytes, as SceneLamp does.
    Ok(raw)
}
fn bank(raw: &[u8]) -> usize {
    2 + 6 * usize::from(raw[1] - 1)
}

#[derive(Default)]
struct Lighting {
    held: Option<Held>,
    manual: bool,
}
impl Lighting {
    fn sync(
        &mut self,
        dev: &mut impl Device,
        desired: Option<Light>,
        verify: bool,
    ) -> Result<(), Fault> {
        if desired.is_none() {
            self.manual = false;
        }
        if self.manual || (desired.is_none() && self.held.is_none()) {
            return Ok(());
        }
        if let (Some(held), Some(([r, g, b], level))) = (&self.held, desired) {
            let p = bank(&held.expected);
            if !verify && held.pending.is_none() && held.expected[p + 1..p + 5] == [r, g, b, level]
            {
                return Ok(());
            }
        }
        let current = lamp(dev)?;
        let p = bank(&current);
        if current[41] != 1
            || current[p] != current[1]
            || !(20..=100).contains(&current[p + 4])
            || !matches!((current[1], current[p + 5]), (1, 1..=10) | (3, 255))
            || self
                .held
                .as_mut()
                .is_some_and(|held| !held.accept(&current))
        {
            // A manual change to any bank or power state takes precedence.
            self.held = None;
            self.manual = desired.is_some();
            return Ok(());
        }
        let held = self.held.get_or_insert_with(|| Held::new(current.clone()));
        let next = if let Some(([r, g, b], level)) = desired {
            let mut next = current.clone();
            next[p + 1..p + 5].copy_from_slice(&[r, g, b, level]);
            next
        } else {
            held.original.clone()
        };
        if current != next {
            let mut data = [0x20; 7];
            data[1..].copy_from_slice(&next[p..p + 6]);
            held.pending = Some(next);
            if dev.request(Command::Light(data))? != data {
                return Err(Fault::Invalid);
            }
            dev.settle(75);
            let mut after = lamp(dev)?;
            if after == current {
                dev.settle(375);
                after = lamp(dev)?;
            }
            held.verify(&after)?;
        }
        if desired.is_none() {
            self.held = None;
        }
        Ok(())
    }
}

#[derive(Default)]
pub(crate) struct Controller {
    path: Option<Vec<u16>>,
    panel: Option<Panel>,
    lighting: Lighting,
    recheck: bool,
}

impl Controller {
    fn same_device(&mut self, path: &[u16]) -> bool {
        if self.path.as_deref().is_some_and(|old| old != path) {
            *self = Self::default();
            return false;
        }
        true
    }
    pub(crate) fn apply(
        &mut self,
        display: Display<'_>,
        light: Option<Light>,
    ) -> Result<Outcome, Fault> {
        let verify = self.recheck;
        self.recheck = true;
        let _guard = transaction()?;
        let mut dev = Session::connect()?;
        if display != Display::Observe {
            if !self.same_device(&dev.path) {
                return Ok(Outcome::Yielded);
            }
            self.path.get_or_insert_with(|| dev.path.clone());
        }
        let outcome = self.step(&mut dev, display, light, verify)?;
        self.recheck = display == Display::Observe;
        Ok(outcome)
    }

    fn step(
        &mut self,
        dev: &mut impl Device,
        display: Display<'_>,
        light: Option<Light>,
        verify: bool,
    ) -> Result<Outcome, Fault> {
        if display == Display::Observe {
            return Ok(if scene::is_entry(&screen(dev)?) {
                Outcome::Entry
            } else {
                Outcome::Other
            });
        }
        match display {
            Display::Lyric(line) => {
                text_report(Channel::Native, line).map_err(|_| Fault::Invalid)?;
            }
            Display::Caption(line) => {
                text_report(Channel::Caption, line).map_err(|_| Fault::Invalid)?;
            }
            _ => {}
        }
        if light.is_some_and(|(_, level)| !(20..=100).contains(&level)) {
            return Err(Fault::Invalid);
        }
        let observed = screen(dev)?;
        if let Some(panel) = &mut self.panel {
            if !panel.settings.accept(&observed) {
                // Yield even when the best-effort cleanup fails. A later poll
                // must never reclaim a picture the user just selected.
                let _ = panel.moved(dev, observed);
                return Ok(self.yield_to_user(dev));
            }
            if verify || panel.due(display) {
                if !panel.check(dev)? {
                    return Ok(self.yield_to_user(dev));
                }
                panel.display(dev, display)?;
            }
        } else {
            let panel = self.panel.insert(Panel::new(dev, observed)?);
            panel.display(dev, display)?;
        }
        self.lighting.sync(dev, light, verify)?;
        Ok(Outcome::Synced)
    }
    fn yield_to_user(&mut self, dev: &mut impl Device) -> Outcome {
        self.panel = None;
        let _ = self.lighting.sync(dev, None, true);
        Outcome::Yielded
    }

    pub(crate) fn release(&mut self) -> Result<(), Fault> {
        if self.panel.is_some() || self.lighting.held.is_some() {
            self.recheck = true;
            let _guard = transaction()?;
            let mut dev = Session::connect()?;
            if !self.same_device(&dev.path) {
                return Ok(());
            }
            self.finish(&mut dev)?;
        }
        *self = Self::default();
        Ok(())
    }
    fn finish(&mut self, dev: &mut impl Device) -> Result<(), Fault> {
        let display = (|| {
            if let Some(panel) = &mut self.panel {
                let observed = screen(dev)?;
                if !panel.settings.accept(&observed) {
                    panel.moved(dev, observed)?;
                } else if panel.check(dev)? {
                    panel.restore(dev)?;
                }
                self.panel = None;
            }
            Ok(())
        })();
        // Lamp ownership is independent, including when screen recovery failed.
        display.and(self.lighting.sync(dev, None, true))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const LIGHT: Option<Light> = Some(([90, 110, 255], 100));
    #[derive(Clone, Debug, Eq, PartialEq)]
    struct Fields {
        screen: Vec<u8>,
        caption: Vec<u8>,
        cue: Vec<u8>,
        lamp: Vec<u8>,
    }
    struct Fake {
        fields: Fields,
        reads: Vec<u8>,
        writes: Vec<(u8, Vec<u8>)>,
        lose_ack: Option<u8>,
    }
    impl Fake {
        fn new() -> Self {
            let mut lamp = vec![0; 44];
            lamp[..8].copy_from_slice(&[32, 1, 1, 15, 23, 77, 90, 4]);
            lamp[14..20].copy_from_slice(&[3, 15, 23, 77, 45, 255]);
            lamp[38] = 7;
            lamp[41] = 1;
            Self {
                fields: Fields {
                    screen: vec![0, 240, 180, 200, 0, 1, 1, 3, 255, 1, 0, 0],
                    caption: b"old".to_vec(),
                    cue: b"previous".to_vec(),
                    lamp,
                },
                reads: vec![],
                writes: vec![],
                lose_ack: None,
            }
        }
    }

    // Emulate Hid.cs at the report boundary, including the different EF layouts.
    impl Device for Fake {
        fn request(&mut self, cmd: Command<'_>) -> Result<Vec<u8>, Fault> {
            let report = cmd.report()?;
            let op = report[3];
            let data = &report[6..6 + report[5] as usize];
            let f = &mut self.fields;
            if matches!(op, 0xee | 0x6a | 0xe7) {
                self.reads.push(op);
            } else {
                self.writes.push((op, data.to_vec()));
            }
            let reply = match op {
                0xee => f.screen.clone(),
                0x6a => f.lamp.clone(),
                0xe7 => {
                    let value = if data[0] == 0 { &f.caption } else { &f.cue };
                    let mut raw = vec![
                        data[0],
                        if data[0] == 0 { 16 } else { 80 },
                        50,
                        value.len() as u8,
                    ];
                    raw.extend(value);
                    raw
                }
                0xef => {
                    assert_eq!(data[1..4], f.screen[1..4]);
                    if data[5] == 0 {
                        f.screen[9..].copy_from_slice(&data[6..]);
                    } else {
                        f.screen[..9].copy_from_slice(data);
                    }
                    vec![]
                }
                0xe8 => {
                    assert_eq!(data[1] as usize, data.len() - 2);
                    let target = if data[0] == 0 {
                        &mut f.caption
                    } else {
                        &mut f.cue
                    };
                    *target = data[2..].to_vec();
                    vec![1]
                }
                0x6b => {
                    assert_eq!(data[0], 0x20);
                    assert_eq!(data[1], f.lamp[1]);
                    let p = bank(&f.lamp);
                    f.lamp[p..p + 6].copy_from_slice(&data[1..]);
                    data.to_vec()
                }
                _ => panic!("Unexpected operation {op:x}"),
            };
            if self.lose_ack == Some(op) {
                self.lose_ack = None;
                return Err(Fault::Timeout);
            }
            Ok(reply)
        }
    }

    #[test]
    fn steady_scene_polls_once_and_release_restores_each_active_bank() {
        for effect in [1, 3] {
            let mut d = Fake::new();
            d.fields.lamp[1] = effect;
            let original = d.fields.clone();
            let mut c = Controller::default();
            assert_eq!(
                c.step(&mut d, Display::Idle, LIGHT, false),
                Ok(Outcome::Synced)
            );
            assert_eq!(
                d.writes[0],
                (0xef, vec![2, 240, 180, 200, 0, 1, 2, 10, 255])
            );
            let p = bank(&d.fields.lamp);
            assert_eq!(&d.fields.lamp[p + 1..p + 5], &[90, 110, 255, 100]);
            assert_eq!(d.fields.lamp[p + 5], original.lamp[p + 5]);
            d.reads.clear();
            d.writes.clear();
            c.step(&mut d, Display::Idle, LIGHT, false).unwrap();
            assert_eq!(d.reads, [0xee]);
            assert!(d.writes.is_empty());
            c.step(&mut d, Display::Caption("处理中"), None, false)
                .unwrap();
            assert_eq!(d.fields.lamp, original.lamp);
            assert_eq!(d.fields.caption, "处理中".as_bytes());
            c.step(&mut d, Display::Lyric("line"), LIGHT, false)
                .unwrap();
            assert_eq!(&d.fields.screen[9..], &NATIVE);
            assert_eq!(d.fields.cue, b"line");
            c.finish(&mut d).unwrap();
            d.fields.screen[0] = 0;
            assert_eq!(d.fields, original);
        }
    }

    #[test]
    fn native_renewal_only_repeats_current_line_and_restores_after_expiry() {
        let mut d = Fake::new();
        let mut c = Controller::default();
        let line = Display::Lyric("one");
        c.step(&mut d, line, None, false).unwrap();
        assert_eq!(d.writes.len(), 2);
        assert!(
            c.panel.as_ref().unwrap().refresh.unwrap()
                <= Instant::now() + Duration::from_millis(1250)
        );
        c.step(&mut d, line, None, false).unwrap();
        assert_eq!(d.writes.len(), 2);
        c.panel.as_mut().unwrap().refresh = Some(Instant::now());
        c.step(&mut d, line, None, false).unwrap();
        assert_eq!(d.writes.len(), 3);
        assert!(
            c.panel.as_ref().unwrap().refresh.unwrap() > Instant::now() + Duration::from_secs(2)
        );
        c.step(&mut d, Display::Lyric("two"), None, false).unwrap();
        assert_eq!(d.fields.cue, b"two");
        d.fields.cue.clear();
        c.finish(&mut d).unwrap();
        assert_eq!(d.fields.cue, b"previous");
        assert_eq!(&d.fields.screen[9..], &[1, 0, 0]);
    }

    #[test]
    fn switching_back_to_idle_does_not_replay_the_old_channel() {
        let mut d = Fake::new();
        let mut c = Controller::default();
        c.step(&mut d, Display::Idle, None, false).unwrap();
        d.fields.cue.clear(); // Previous cue expires after taking the backup.
        c.step(&mut d, Display::Lyric("test"), None, false).unwrap();
        c.step(&mut d, Display::Caption("task"), None, false)
            .unwrap();
        assert!(d.fields.cue.is_empty());
        c.step(&mut d, Display::Idle, None, false).unwrap();
        assert!(d.fields.cue.is_empty());
        c.finish(&mut d).unwrap();
        assert_eq!(d.fields.cue, b"previous");
    }

    #[test]
    fn physical_key_yields_without_reselecting_and_observe_is_read_only() {
        let mut d = Fake::new();
        let mut c = Controller::default();
        d.fields.cue.clear();
        let line = Display::Lyric("test");
        c.step(&mut d, line, LIGHT, false).unwrap();
        d.fields.screen[5..8].copy_from_slice(&IDLE);
        d.writes.clear();
        assert_eq!(c.step(&mut d, line, LIGHT, false), Ok(Outcome::Yielded));
        assert!(d.fields.cue.is_empty());
        assert!(d.writes.iter().all(|(op, v)| *op != 0xef || v[5] == 0));
        assert_eq!(d.fields.lamp, Fake::new().fields.lamp);
        d.writes.clear();
        assert_eq!(
            c.step(&mut d, Display::Observe, LIGHT, false),
            Ok(Outcome::Entry)
        );
        d.fields.screen[7] = 9;
        assert_eq!(
            c.step(&mut d, Display::Observe, LIGHT, false),
            Ok(Outcome::Other)
        );
        c.finish(&mut d).unwrap();
        assert!(d.writes.is_empty());
    }

    #[test]
    fn never_undo_external_text_cue_or_lamp_changes() {
        for (display, channel) in [(Display::Caption("one"), 0), (Display::Lyric("one"), 14)] {
            let mut d = Fake::new();
            let mut c = Controller::default();
            c.step(&mut d, display, LIGHT, false).unwrap();
            d.fields.lamp[4] = 132;
            if channel == 0 {
                d.fields.caption = b"external".to_vec();
            } else {
                d.fields.cue = b"external".to_vec();
            }
            d.writes.clear();
            assert_eq!(c.step(&mut d, display, LIGHT, true), Ok(Outcome::Yielded));
            c.finish(&mut d).unwrap();
            assert!(d.writes.is_empty());
        }
    }

    #[test]
    fn lost_ack_recovers_if_hardware_already_applied_the_write() {
        for (op, display) in [
            (0xef, Display::Idle),
            (0xe8, Display::Caption("test")),
            (0xe8, Display::Lyric("test")),
            (0x6b, Display::Idle),
        ] {
            let mut d = Fake::new();
            let mut c = Controller::default();
            let original = d.fields.clone();
            d.lose_ack = Some(op);
            assert_eq!(c.step(&mut d, display, LIGHT, false), Err(Fault::Timeout));
            c.finish(&mut d).unwrap();
            d.fields.screen[0] = 0;
            assert_eq!(d.fields, original);
        }
    }

    #[test]
    fn old_screen_falls_back_to_caption_and_incompatible_lights_are_skipped() {
        for (index, value) in [(41, 0), (1, 2), (7, 0)] {
            let mut d = Fake::new();
            let mut c = Controller::default();
            d.fields.lamp[index] = value;
            d.fields.screen.truncate(9);
            c.step(&mut d, Display::Lyric("test"), LIGHT, false)
                .unwrap();
            assert_eq!(d.fields.caption, b"test");
            c.finish(&mut d).unwrap();
            assert!(d
                .writes
                .iter()
                .all(|(op, v)| *op != 0x6b && (*op != 0xe8 || v[0] == 0)));
        }
    }

    #[test]
    fn changing_a_light_manually_stops_only_lighting_until_reenabled() {
        let mut d = Fake::new();
        let mut c = Controller::default();
        c.step(&mut d, Display::Idle, LIGHT, false).unwrap();
        d.fields.lamp[5] = 1;
        let manual = d.fields.lamp.clone();
        c.step(
            &mut d,
            Display::Caption("text"),
            Some(([1, 2, 3], 80)),
            false,
        )
        .unwrap();
        assert_eq!(d.fields.caption, b"text");
        assert!(c.lighting.manual);
        c.step(&mut d, Display::Idle, LIGHT, false).unwrap();
        assert_eq!(d.fields.lamp, manual);
        c.step(&mut d, Display::Idle, None, false).unwrap();
        c.step(&mut d, Display::Idle, LIGHT, false).unwrap();
        assert_ne!(d.fields.lamp, manual);
        c.finish(&mut d).unwrap();
        assert_eq!(d.fields.lamp, manual);
    }

    #[test]
    fn failed_rollback_keeps_the_backup_but_never_overwrites_a_later_edit() {
        let mut d = Fake::new();
        let mut c = Controller::default();
        c.step(&mut d, Display::Caption("text"), LIGHT, false)
            .unwrap();
        d.lose_ack = Some(0xe8);
        assert_eq!(c.finish(&mut d), Err(Fault::Timeout));
        assert_eq!(d.fields.lamp, Fake::new().fields.lamp);
        assert!(c.panel.is_some());
        d.fields.caption = b"external".to_vec();
        d.writes.clear();
        c.finish(&mut d).unwrap();
        assert!(d.writes.is_empty());
        assert_eq!(d.fields.caption, b"external");
    }

    #[test]
    fn changed_interface_cannot_inherit_a_backup() {
        let mut c = Controller {
            path: Some(vec![10, 0]),
            ..Controller::default()
        };
        let mut d = Fake::new();
        c.step(&mut d, Display::Caption("test"), LIGHT, false)
            .unwrap();
        assert!(!c.same_device(&[11, 0]));
        d.writes.clear();
        c.finish(&mut d).unwrap();
        assert!(d.writes.is_empty());
    }

    #[test]
    fn invalid_requests_do_not_issue_commands() {
        let mut d = Fake::new();
        let mut c = Controller::default();
        assert_eq!(
            c.step(&mut d, Display::Caption("a\n"), None, false),
            Err(Fault::Invalid)
        );
        assert_eq!(
            c.step(&mut d, Display::Idle, Some(([1, 2, 3], 19)), false),
            Err(Fault::Invalid)
        );
        assert!(d.reads.is_empty() && d.writes.is_empty());
        for cmd in [
            Command::WriteText(1, b"x"),
            Command::WriteText(14, &[1; 49]),
            Command::Light([0; 7]),
            Command::Overlay([0; 3], [2, 0, 0]),
            Command::Select([0; 3], [0; 3]),
            Command::Select([0; 3], [1, 255, 254]),
        ] {
            assert_eq!(cmd.report(), Err(Fault::Invalid));
        }
    }
}
