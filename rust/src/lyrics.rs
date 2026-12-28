//! A160 text layout and native lyric paging. All times are milliseconds.
//! Pages are prepared when the track changes. Seeking does not allocate.

const PANEL_WIDTH: usize = 32;

fn units(c: char) -> usize {
    if c.is_ascii() {
        1
    } else {
        2
    }
}

/// Match Bar.Fit, including its removal of both halves of every UTF-16 pair.
pub fn fit(text: &str) -> String {
    let mut out = String::with_capacity(text.len().min(48));
    let mut width = 0;
    for c in text
        .chars()
        .filter(|c| !c.is_control() && c.len_utf16() == 1)
    {
        width += units(c);
        if width > PANEL_WIDTH {
            break;
        }
        out.push(c);
    }
    out
}

// Enhanced LRC tags such as <0:45.12> or <123:05:001>.
fn tag_len(text: &str) -> Option<usize> {
    let bytes = text.as_bytes();
    let mut at = 1;
    while bytes.get(at)?.is_ascii_digit() && at <= 3 {
        at += 1;
    }
    if at < 2
        || bytes.get(at)? != &b':'
        || !(b'0'..=b'5').contains(bytes.get(at + 1)?)
        || !bytes.get(at + 2)?.is_ascii_digit()
    {
        return None;
    }
    at += 3;
    if matches!(bytes.get(at)?, b'.' | b':') {
        at += 1;
        let start = at;
        while bytes.get(at)?.is_ascii_digit() && at - start < 3 {
            at += 1;
        }
        if at == start {
            return None;
        }
    }
    (*bytes.get(at)? == b'>').then_some(at + 1)
}

pub(crate) fn normalize(mut text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    let mut space = false;
    while let Some(c) = text.chars().next() {
        if c == '<' {
            if let Some(n) = tag_len(text) {
                text = &text[n..];
                continue;
            }
        }
        text = &text[c.len_utf8()..];
        if c == '\\' && text.starts_with('n') {
            text = &text[1..];
            space = true;
        } else if c.is_whitespace() {
            space = true;
        } else if c.len_utf16() == 1
            && !c.is_control()
            && !matches!(c, '\u{fe0f}' | '\u{200b}' | '\u{200d}' | '\u{feff}')
        {
            if space && !out.is_empty() {
                out.push(' ');
            }
            out.push(c);
            space = false;
        }
    }
    out
}

fn break_cost(before: char, after: char, suffix: &str) -> usize {
    const BREAKS: &str = "，。！？、；：,.!?;:—-…";
    const STARTS: &[&str] = &[
        "可是",
        "如果",
        "因为",
        "所以",
        "只是",
        "但是",
        "还是",
        "直到",
        "然后",
        "让我们",
        "我想",
        "你说",
        "也许",
        "就像",
        "仿佛",
        "是否",
        "再也",
        "却又",
        "而我",
        "原来",
        "我们",
        "你们",
        "他们",
    ];
    if BREAKS.contains(after) {
        70
    } else if BREAKS.contains(before) {
        0
    } else if before == ' ' || after == ' ' {
        2
    } else if before.is_ascii() && after.is_ascii() {
        80
    } else if STARTS.iter().any(|word| suffix.starts_with(*word)) {
        3
    } else if "了啊吧吗呢呀过着".contains(before) {
        5
    } else if "的地得了着吗吧呢啊".contains(after)
        || "把被和向在从与让这那".contains(before)
        || before == after
    {
        24
    } else {
        10
    }
}

/// Balance the last two pages and prefer punctuation or semantic boundaries.
pub fn split(text: &str, width: usize) -> Vec<String> {
    paginate(&normalize(text), width.clamp(8, PANEL_WIDTH))
}

fn paginate(mut rest: &str, width: usize) -> Vec<String> {
    let mut remaining: usize = rest.chars().map(units).sum();
    let mut pages = Vec::new();
    while remaining > width {
        let last_pair = remaining <= 2 * width;
        let target = if last_pair {
            remaining.div_ceil(2)
        } else {
            width
        };
        let mut used = 0;
        let mut closest = usize::MAX;
        let mut end = 0;
        for (start, before) in rest.char_indices() {
            used += units(before);
            if used > width {
                break;
            }
            if used < width / 3 {
                continue;
            }
            let boundary = start + before.len_utf8();
            let suffix = &rest[boundary..];
            // remaining > width, so there is always a next character here.
            let after = suffix.chars().next().expect("non-final boundary");
            let mut score = used.abs_diff(target) + break_cost(before, after, suffix);
            if last_pair && remaining - used > width && after != ' ' {
                score += 35;
            }
            if remaining - used < width / 4 {
                score += 16;
            }
            if score < closest {
                closest = score;
                end = boundary;
            }
        }
        let page = &rest[..end];
        pages.push(page.trim_end().to_owned());
        remaining -= page.chars().map(units).sum::<usize>();
        rest = &rest[end..];
        if let Some(next) = rest.strip_prefix(' ') {
            remaining -= 1;
            rest = next;
        }
    }
    if !rest.is_empty() {
        pages.push(rest.to_owned());
    }
    pages
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Language {
    Auto,
    Original,
    Translation,
    Both,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Page<'a> {
    pub display: &'a str,
    pub number: usize,
    pub total: usize,
    pub translated: bool,
}

struct Pages {
    text: Vec<String>,
    ends: Vec<usize>,
}

impl Pages {
    fn new(text: &str, width: usize) -> Self {
        let text = paginate(text, width);
        let mut time = 0;
        let ends = text
            .iter()
            .map(|part| {
                time += 10 + part.chars().map(units).sum::<usize>();
                time
            })
            .collect();
        Self { text, ends }
    }

    fn ticks(&self) -> usize {
        self.ends.last().copied().unwrap_or(0)
    }
}

struct Cue {
    at: i64,
    original: Pages,
    translation: Pages,
}

pub struct NativeTrack {
    cues: Vec<Cue>,
}

impl NativeTrack {
    /// Input rows carry a timestamp and pre-aligned original and translation.
    /// Empty originals mark pauses. Duplicate timestamps merge in input order.
    pub fn new(rows: &[(i64, &str, &str)], width: usize) -> Self {
        let width = width.clamp(8, PANEL_WIDTH);
        let mut merged = std::collections::BTreeMap::<i64, (String, String)>::new();
        for &(at, original, translation) in rows {
            let (first, second) = merged.entry(at).or_default();
            for line in [original, translation] {
                let value = normalize(line);
                if value.is_empty() || value == *first || value == *second {
                    continue;
                }
                if first.is_empty() {
                    *first = value;
                } else {
                    if !second.is_empty() {
                        second.push(' ');
                    }
                    second.push_str(&value);
                }
            }
        }
        let cues = merged
            .into_iter()
            .map(|(at, (a, b))| Cue {
                at,
                original: Pages::new(&a, width),
                translation: Pages::new(&b, width),
            })
            .collect();
        Self { cues }
    }

    /// Uses the timing of Lyrics.Page with native motion enabled.
    /// duration_ms = 0 means unknown. With hold, pauses keep the previous line.
    pub fn page(&self, ms: i64, duration_ms: i64, lang: Language, hold: bool) -> Option<Page<'_>> {
        let mut i = self
            .cues
            .partition_point(|cue| cue.at <= ms)
            .checked_sub(1)?;
        while self.cues[i].original.text.is_empty() {
            if !hold {
                return None;
            }
            i = i.checked_sub(1)?;
        }
        let cue = &self.cues[i];
        let left = cue.original.text.len();
        let right = cue.translation.text.len();
        let count = (left + right) as i64;
        let span = if let Some(next) = self.cues.get(i + 1) {
            next.at.saturating_sub(cue.at)
        } else if duration_ms > cue.at {
            duration_ms.saturating_sub(cue.at).min(9000)
        } else {
            (1500 * count).max(4000)
        }
        .clamp(1, (2300 * count).max(5000));

        let both = right > 0
            && (lang == Language::Both || (lang == Language::Auto && span >= 1550 * count));
        let translate = right > 0 && lang == Language::Translation;
        let original_ticks = if translate { 0 } else { cue.original.ticks() };
        let ticks = original_ticks
            + if both || translate {
                cue.translation.ticks()
            } else {
                0
            };
        let elapsed = ms.saturating_sub(cue.at).min(span);
        let tick = (elapsed as u128 * ticks as u128 / span as u128) as usize;
        let translated = translate || (both && tick >= original_ticks);
        let (pages, local_tick) = if translated {
            (&cue.translation, tick - original_ticks)
        } else {
            (&cue.original, tick)
        };
        let n = pages
            .ends
            .partition_point(|&end| end <= local_tick)
            .min(pages.text.len() - 1);
        Some(Page {
            display: &pages.text[n],
            number: 1 + n + if both && translated { left } else { 0 },
            total: if both { left + right } else { pages.text.len() },
            translated,
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn caption_and_paging_have_distinct_whitespace_rules() {
        assert_eq!(fit("A\t中🪐\rB"), "A中B");
        assert_eq!(fit(&format!("{}中文", "x".repeat(31))), "x".repeat(31));
        assert_eq!(fit(&"星".repeat(17)), "星".repeat(16));
        assert_eq!(
            split(" <0:05.1>A\t 中🪐\\nB\u{fe0f}<123:02:300>\n", 32),
            ["A 中 B"]
        );
        assert_eq!(split(" <7:65> \u{200b}", 32), ["<7:65>"]);
        assert!(split("🪐\t", 10).is_empty());
    }

    #[test]
    fn every_page_fits_even_on_mixed_width_input() {
        for width in 0..=36 {
            for text in [
                "城市慢慢安静下来，远方的灯一盏一盏亮起",
                "A tiny pixel bar 亮起了蓝色的灯",
                "abcdefghijklmnopqrstuvwxy",
                "a       b   c",
            ] {
                let pages = split(text, width);
                assert_eq!(pages.concat().replace(' ', ""), text.replace(' ', ""));
                for page in pages {
                    assert!(!page.is_empty());
                    assert_eq!(page, fit(&page));
                    assert!(page.chars().map(units).sum::<usize>() <= width.clamp(8, 32));
                    assert!(page.len() <= 48);
                }
            }
        }
    }

    #[test]
    fn native_pages_are_seekable_and_hold_through_pauses() {
        let t = NativeTrack::new(
            &[
                (6000, "", ""),
                (8000, "再见", ""),
                (1000, "城市慢慢安静下来，远方的灯一盏一盏亮起", ""),
            ],
            28,
        );
        let read = |ms, hold| t.page(ms, 0, Language::Original, hold).map(|p| p.display);
        assert_eq!(read(999, true), None);
        assert_eq!(read(6000, false), None);
        assert_eq!(read(7500, true), Some("远方的灯一盏一盏亮起"));
        assert_eq!(read(1100, true), Some("城市慢慢安静下来，"));
        assert_eq!(read(8000, true), Some("再见"));
    }

    #[test]
    fn translation_weight_and_exact_boundaries() {
        let t = NativeTrack::new(&[(0, "AB", ""), (0, "中", ""), (2500, "Next", "")], 28);
        let read = |ms, lang| t.page(ms, 0, lang, false).unwrap();
        assert_eq!(read(2499, Language::Auto).display, "AB");
        assert_eq!(read(1249, Language::Both).number, 1);
        assert_eq!(
            read(1250, Language::Both),
            Page {
                display: "中",
                number: 2,
                total: 2,
                translated: true
            }
        );
        assert_eq!(read(0, Language::Translation).display, "中");
        assert_eq!(read(2500, Language::Translation).display, "Next");
    }
}
