//! Pure scene and physical screen-key decisions for the A160.
//! Inputs use the same numeric values as SceneRules.cs and PocketSwitch.cs.

/// Keep discriminants in sync with C# SceneKind for offline comparisons.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
#[repr(u8)]
pub enum Scene {
    Wallpaper = 0,
    Lyrics = 1,
    Working = 2,
    Done = 3,
    Aborted = 4,
    Shutdown = 5,
    Welcome = 6,
}

impl Scene {
    /// Lighting cue index before applying the user's lighting settings.
    pub fn tone(self) -> u8 {
        match self {
            Self::Wallpaper | Self::Welcome => 0,
            Self::Working => 1,
            Self::Done => 2,
            Self::Aborted => 3,
            Self::Lyrics => 4,
            Self::Shutdown => 5,
        }
    }
}

/// Priorities: 0 music first, 1 task first, 2 completion alerts only,
/// 3 music only, 4 tasks only. Pose: 0 idle, 1 working, 2 done, 3 aborted.
pub fn decide(priority: u8, shutdown: bool, welcome: bool, pose: u8, playing: bool) -> Scene {
    if shutdown {
        return Scene::Shutdown;
    }
    if playing && matches!(priority, 0 | 3) {
        return Scene::Lyrics;
    }
    if welcome {
        return Scene::Welcome;
    }

    let pose = if priority == 3 { 0 } else { pose };
    let playing = playing && priority != 4;
    match pose {
        2 => Scene::Done,
        3 => Scene::Aborted,
        1 if priority != 2 && (!playing || priority == 1) => Scene::Working,
        _ if playing => Scene::Lyrics,
        _ => Scene::Wallpaper,
    }
}

/// A decoded Screen() reply holds the mode, category and slot at offsets 5..8.
pub fn is_entry(screen: &[u8]) -> bool {
    matches!(screen.get(5..8), Some([1, 2, 10]))
}

/// RGB and overlay changes do not mean that the user switched pictures.
pub fn moved(before: &[u8], after: &[u8]) -> bool {
    matches!((before.get(5..8), after.get(5..8)), (Some(a), Some(b)) if a != b)
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum KeyAction {
    Keep,
    Yield,
    ResumeSmart,
}

/// Timing state only. Reset on disconnect, a failed read or disabling the key.
#[derive(Debug, Default)]
pub struct EntryDelay {
    first_ms: Option<u64>,
}

impl EntryDelay {
    const NORMAL_MS: u64 = 460;
    const CONFIRM_MS: u64 = 240;

    pub fn interval_ms(&self) -> u64 {
        if self.first_ms.is_some() {
            Self::CONFIRM_MS
        } else {
            Self::NORMAL_MS
        }
    }

    pub fn reset(&mut self) {
        self.first_ms = None;
    }

    /// Require matching reads at least 225 ms apart and at most 2 s apart.
    /// The 15 ms tolerance mirrors the Windows timer used in PocketSwitch.cs.
    pub fn confirm(&mut self, entry: bool, now_ms: u64) -> bool {
        if !entry {
            self.reset();
            return false;
        }
        match self.first_ms.and_then(|t| now_ms.checked_sub(t)) {
            None | Some(2001..) => {
                self.first_ms = Some(now_ms);
                false
            }
            Some(elapsed) if elapsed < Self::CONFIRM_MS - 15 => false,
            Some(_) => {
                self.reset();
                true
            }
        }
    }

    /// Call only while key tracking is enabled. Pass the expected screen while
    /// controlling it, then None after yielding to a manual selection.
    pub fn observe(&mut self, expected: Option<&[u8]>, observed: &[u8], now_ms: u64) -> KeyAction {
        if let Some(screen) = expected {
            self.reset();
            if !moved(screen, observed) {
                return KeyAction::Keep;
            }
            // The manual switch can land directly on the entry preset.
            self.confirm(is_entry(observed), now_ms);
            return KeyAction::Yield;
        }
        if self.confirm(is_entry(observed), now_ms) {
            KeyAction::ResumeSmart
        } else {
            KeyAction::Keep
        }
    }
}

/// Schedule the next refresh of the current lyric. The first one is relative
/// to the start of the write because a preset change can obscure the new cue.
pub fn refresh_at_ms(entering: bool, started_ms: u64, finished_ms: u64) -> u64 {
    if entering {
        started_ms.saturating_add(1250)
    } else {
        finished_ms.saturating_add(3500)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const ENTRY: [u8; 8] = [0, 255, 255, 255, 0, 1, 2, 10];
    const OTHER: [u8; 8] = [0, 255, 255, 255, 0, 1, 1, 3];

    #[test]
    fn music_and_task_priority() {
        use Scene::*;
        // Rows are priorities. Columns are idle, working, done and aborted.
        let expected = [
            [Lyrics; 4],
            [Lyrics, Working, Done, Aborted],
            [Lyrics, Lyrics, Done, Aborted],
            [Lyrics; 4],
            [Wallpaper, Working, Done, Aborted],
        ];
        for (priority, row) in expected.into_iter().enumerate() {
            for (pose, scene) in row.into_iter().enumerate() {
                assert_eq!(
                    decide(priority as u8, false, false, pose as u8, true),
                    scene
                );
            }
        }
        assert_eq!(decide(2, false, false, 1, false), Wallpaper);
        assert_eq!(decide(3, false, false, 2, false), Wallpaper);
        assert_eq!(decide(0, false, false, 1, false), Working);
        assert_eq!(decide(0, false, false, 0, false), Wallpaper);
    }

    #[test]
    fn timers_greetings_and_cue_numbers() {
        use Scene::*;
        for priority in 0..=4 {
            assert_eq!(decide(priority, true, true, 2, true), Shutdown);
            assert_eq!(decide(priority, false, true, 3, false), Welcome);
            let expected = if matches!(priority, 0 | 3) {
                Lyrics
            } else {
                Welcome
            };
            assert_eq!(decide(priority, false, true, 3, true), expected);
        }
        let scenes = [Wallpaper, Lyrics, Working, Done, Aborted, Shutdown, Welcome];
        assert_eq!(scenes.map(Scene::tone), [0, 4, 1, 2, 3, 5, 0]);
    }

    #[test]
    fn only_address_bytes_count() {
        assert!(is_entry(&ENTRY));
        for n in 0..8 {
            assert!(!is_entry(&ENTRY[..n]));
            assert!(!moved(&OTHER, &ENTRY[..n]));
            assert!(!moved(&ENTRY[..n], &OTHER));
        }
        let mut full = [0; 12];
        full[..8].copy_from_slice(&ENTRY);
        for i in 0..full.len() {
            let mut changed = full;
            changed[i] ^= 1;
            assert_eq!(moved(&full, &changed), (5..8).contains(&i));
            assert_eq!(is_entry(&changed), !(5..8).contains(&i));
        }
    }

    #[test]
    fn manual_selection_and_resume() {
        use KeyAction::*;
        let mut key = EntryDelay::default();
        assert_eq!(key.observe(Some(&ENTRY), &ENTRY, 0), Keep);
        assert_eq!(key.observe(Some(&ENTRY), &OTHER, 460), Yield);
        assert_eq!(key.observe(None, &ENTRY, 920), Keep);
        assert_eq!(key.interval_ms(), 240);
        assert_eq!(key.observe(None, &OTHER, 1160), Keep);
        assert_eq!(key.interval_ms(), 460);
        assert_eq!(key.observe(None, &ENTRY, 1620), Keep);
        assert_eq!(key.observe(None, &ENTRY, 1860), ResumeSmart);
        assert_eq!(key.interval_ms(), 460);
        assert_eq!(key.observe(Some(&OTHER), &ENTRY, 2320), Yield);
        assert_eq!(key.observe(None, &ENTRY, 2560), ResumeSmart);
    }

    #[test]
    fn entry_window_includes_endpoints_and_handles_clock_changes() {
        let mut key = EntryDelay::default();
        assert!(!key.confirm(true, 0));
        assert!(!key.confirm(true, 224));
        assert!(key.confirm(true, 225));
        assert!(!key.confirm(true, 500));
        assert!(key.confirm(true, 2500));
        assert!(!key.confirm(true, 3000));
        assert!(!key.confirm(true, 5001));
        assert!(!key.confirm(true, 4900));
        assert!(key.confirm(true, 5140));
        assert!(!key.confirm(true, 5400));
        key.reset();
        assert!(!key.confirm(true, 5700));
    }

    #[test]
    fn first_refresh_uses_start_time() {
        assert_eq!(refresh_at_ms(true, 100, 600), 1350);
        assert_eq!(refresh_at_ms(false, 100, 600), 4100);
    }
}
