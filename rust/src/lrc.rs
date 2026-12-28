//! Single-file UTF-8 LRC parsing, following LyricPages.cs.
use crate::lyrics::normalize;
use std::collections::BTreeMap;

const MAX_INPUT: usize = 1 << 20;
const MAX_STAMPS: usize = 32_768;
const MAX_EXPANDED: usize = 4 << 20;

fn number(bytes: &[u8], min: usize, max: usize) -> Option<i64> {
    if !(min..=max).contains(&bytes.len()) || !bytes.iter().all(u8::is_ascii_digit) {
        return None;
    }
    Some(bytes.iter().fold(0, |n, &b| n * 10 + i64::from(b - b'0')))
}

// Only inspect the maximum possible tag length, even on an unterminated line.
fn offset(input: &str) -> i64 {
    for (i, _) in input.match_indices('[') {
        let suffix = &input.as_bytes()[i + 1..];
        if !suffix
            .get(..7)
            .is_some_and(|s| s.eq_ignore_ascii_case(b"offset:"))
        {
            continue;
        }
        let value = &suffix[7..];
        let Some(end) = value.iter().take(9).position(|&b| b == b']') else {
            continue;
        };
        let (sign, digits) = match &value[..end] {
            [b'-', rest @ ..] => (-1, rest),
            [b'+', rest @ ..] => (1, rest),
            digits => (1, digits),
        };
        if let Some(ms) = number(digits, 1, 7) {
            return sign * ms;
        }
    }
    0
}

// The input begins immediately after '['. Return milliseconds and bytes through ']'.
fn stamp(suffix: &[u8]) -> Option<(i64, usize)> {
    let end = suffix.iter().take(11).position(|&b| b == b']')?;
    let tag = &suffix[..end];
    let colon = tag.iter().position(|&b| b == b':')?;
    let minutes = number(&tag[..colon], 1, 3)?;
    let seconds = number(tag.get(colon + 1..colon + 3)?, 2, 2)?;
    if seconds >= 60 {
        return None;
    }
    let millis = match &tag[colon + 3..] {
        [] => 0,
        [b'.' | b':', digits @ ..] => number(digits, 1, 3)? * [0, 100, 10, 1][digits.len()],
        _ => return None,
    };
    Some((minutes * 60_000 + seconds * 1000 + millis, end + 1))
}

fn han(text: &str) -> bool {
    text.chars().any(|c| ('\u{3400}'..='\u{9fff}').contains(&c))
}

// A literal "\n" always separates two lines. A spaced slash or bar only
// separates languages if exactly one half contains Han characters.
fn pair(text: &str) -> (&str, &str) {
    let mut split = None;
    let mut start = 0;
    for (i, c) in text.char_indices() {
        if i < start {
            continue;
        }
        let right = &text[i + c.len_utf8()..];
        let (left, right, explicit) = match c {
            '\\' if right.starts_with('n') => (&text[..i], &right[1..], true),
            '|' | '/' | '／'
                if text[start..i].ends_with(char::is_whitespace)
                    && right.starts_with(char::is_whitespace) =>
            {
                (text[..i].trim_end(), right.trim_start(), false)
            }
            _ => continue,
        };
        if split.is_some() {
            return (text, "");
        }
        start = text.len() - right.len();
        split = Some((left, right, explicit));
    }
    match split {
        Some((a, b, explicit)) if explicit || han(a) != han(b) => (a, b),
        _ => (text, ""),
    }
}

fn merge((original, translation): &mut (String, String), part: &str) {
    if part.is_empty() || original.as_str() == part || translation.as_str() == part {
        return;
    }
    if original.is_empty() {
        original.push_str(part);
    } else {
        if !translation.is_empty() {
            translation.push(' ');
        }
        translation.push_str(part);
    }
}

/// Return sorted (milliseconds, original, translation) tuples, retaining empty
/// cues. Positive offsets advance the song, so the first time may be negative.
/// A single physical line can carry many stamps. Bound expanded text separately
/// from the one MiB input limit used by the desktop LRC importer.
pub fn parse(input: &str) -> Result<Vec<(i64, String, String)>, &'static str> {
    if input.len() > MAX_INPUT {
        return Err("LRC 文件超过 1 MiB");
    }
    let shift = offset(input);
    let mut map = BTreeMap::new();
    let mut times = Vec::new();
    let mut text = String::new();
    let mut stamps = 0;
    let mut budget = MAX_EXPANDED;

    for line in input.split('\n') {
        text.clear();
        times.clear();
        let mut start = 0;
        for (i, _) in line.match_indices('[') {
            if let Some((at, used)) = stamp(&line.as_bytes()[i + 1..]) {
                stamps += 1;
                if stamps > MAX_STAMPS {
                    return Err("LRC 时间戳过多");
                }
                text.push_str(&line[start..i]);
                start = i + 1 + used;
                times.push(at - shift);
            }
        }
        if times.is_empty() {
            continue;
        }
        text.push_str(&line[start..]);
        let (a, b) = pair(text.trim());
        let (a, b) = (normalize(a), normalize(b));
        let per_stamp = a.len() + b.len() + 2;
        if per_stamp > budget / times.len() {
            return Err("LRC 多时间戳展开后过大");
        }
        budget -= per_stamp * times.len();
        for &at in &times {
            let cue = map.entry(at).or_default();
            merge(cue, &a);
            merge(cue, &b);
        }
    }
    if map.is_empty() {
        return Err("未找到带时间戳的歌词。");
    }
    Ok(map.into_iter().map(|(at, (a, b))| (at, a, b)).collect())
}

/// Parse a single LRC and prepare seekable native-mode pages.
pub fn track(input: &str, width: usize) -> Result<crate::lyrics::NativeTrack, &'static str> {
    let rows = parse(input)?;
    let view: Vec<_> = rows
        .iter()
        .map(|(t, a, b)| (*t, a.as_str(), b.as_str()))
        .collect();
    Ok(crate::lyrics::NativeTrack::new(&view, width))
}
#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn stamps_offsets_order_and_blank_cues() {
        let input = "\u{feff}[ti:Demo]\r\n[1:03.01][0:01:123] test\r\n[0:00.5]\r\n[OFFset:+600]\n[offset:-10]";
        assert_eq!(
            parse(input).unwrap(),
            vec![
                (-100, "".into(), "".into()),
                (523, "test".into(), "".into()),
                (62410, "test".into(), "".into()),
            ]
        );
        let negative = parse("[offset:-200]\n[999:59.999]last").unwrap();
        assert_eq!(negative[0].0, 60_000_199);
    }

    #[test]
    fn same_stamp_and_inline_translations() {
        let input = "[0:00]first\n[0:00] first \n[0:00]一\n[0:00]一\n[0:00]二\n[0:01]one / 一\n[0:02]二 ／ two\n[0:03]blue | 蓝\n[0:04]left\\nright";
        let cues = parse(input).unwrap();
        let lines: Vec<_> = cues
            .iter()
            .map(|(_, a, b)| (a.as_str(), b.as_str()))
            .collect();
        assert_eq!(
            lines,
            [
                ("first", "一 二"),
                ("one", "一"),
                ("二", "two"),
                ("blue", "蓝"),
                ("left", "right"),
            ]
        );
    }

    #[test]
    fn preserve_ambiguous_separators_and_remove_word_tags() {
        let cues = parse("[0:00]red / blue\n[0:01]上 | 下\n[0:02]one / 二 / three\n[0:03]a\\nb\\nc\n[0:04]<1:05.01>小\u{200d}星🌟\t  灯").unwrap();
        let lines: Vec<_> = cues.iter().map(|(_, a, _)| a.as_str()).collect();
        assert_eq!(
            lines,
            [
                "red / blue",
                "上 | 下",
                "one / 二 / three",
                "a b c",
                "小星 灯"
            ]
        );
        assert!(cues.iter().all(|(_, _, b)| b.is_empty()));
    }

    #[test]
    fn reject_invalid_stamps_and_bound_expansion() {
        for bad in [
            "",
            "[ar:test]",
            "[0:60]",
            "[0000:00]",
            "[1:0]",
            "[0:00.]",
            "[0:00:0000]",
            "[0:你]",
        ] {
            assert!(parse(bad).is_err());
        }
        assert!(parse(&"[".repeat(MAX_INPUT + 1)).is_err());
        assert!(parse(&"[0:00]".repeat(MAX_STAMPS + 1)).is_err());
        let amplified = "[0:00]".repeat(100) + &"a".repeat(50_000);
        assert!(parse(&amplified).is_err());
    }
}
