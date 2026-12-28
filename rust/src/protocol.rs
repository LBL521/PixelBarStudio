//! Offline A160 report and pixel encoding, matching Hid.cs and Control.cs.

const REPORT_LEN: usize = 64;
const HEADER_LEN: usize = 6;
const MAX_PAYLOAD: usize = REPORT_LEN - HEADER_LEN - 1;
const WIDTH: usize = 256;
const HEIGHT: usize = 32;
const GROUP_HEADER: usize = 20;
const GROUP_LEN: usize = GROUP_HEADER + 2 * WIDTH;
const FRAME_LEN: usize = 2 * GROUP_LEN;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum ProtocolError {
    PayloadTooLong,
    InvalidReportLength,
    InvalidReplyHeader,
    UnexpectedOperation,
    ChecksumMismatch,
    InvalidCategory,
    InvalidFrameCount,
    InvalidDelay,
    InvalidPixelCount,
}

// The report ID (byte zero) and the padding after the checksum are excluded.
fn checksum(bytes: &[u8]) -> u8 {
    bytes.iter().copied().fold(0, u8::wrapping_add)
}

/// Build a zero-padded HID request without sending anything to a device.
pub fn frame(op: u8, data: &[u8]) -> Result<[u8; REPORT_LEN], ProtocolError> {
    if data.len() > MAX_PAYLOAD {
        return Err(ProtocolError::PayloadTooLong);
    }
    let mut report = [0; REPORT_LEN];
    report[..HEADER_LEN].copy_from_slice(&[0x2e, 0xaa, 0xec, op, 0, data.len() as u8]);
    let end = HEADER_LEN + data.len();
    report[HEADER_LEN..end].copy_from_slice(data);
    report[end] = checksum(&report[1..end]);
    Ok(report)
}

/// Validate a reply and borrow its payload. The A160 accepts both reply tags.
pub fn decode(op: u8, data: &[u8]) -> Result<&[u8], ProtocolError> {
    if data.len() != REPORT_LEN {
        return Err(ProtocolError::InvalidReportLength);
    }
    if data[0] != 0x2f || !matches!(data[1], 0xbb | 0xcc) || data[2] != 0xec || data[4] != 0 {
        return Err(ProtocolError::InvalidReplyHeader);
    }
    if data[3] != op {
        return Err(ProtocolError::UnexpectedOperation);
    }
    let len = usize::from(data[5]);
    if len > MAX_PAYLOAD {
        return Err(ProtocolError::PayloadTooLong);
    }
    let end = HEADER_LEN + len;
    if data[end] != checksum(&data[1..end]) {
        return Err(ProtocolError::ChecksumMismatch);
    }
    Ok(&data[HEADER_LEN..end])
}

/// Pack 1–8 row-major 256 × 32 frames. Any nonzero pixel lights its LED.
/// Each frame contains two groups of 16 rows, with a delay in big-endian ms.
pub fn encode(frames: &[&[u8]], category: u8, delay_ms: u16) -> Result<Vec<u8>, ProtocolError> {
    if !(1..=7).contains(&category) {
        return Err(ProtocolError::InvalidCategory);
    }
    if !(1..=8).contains(&frames.len()) {
        return Err(ProtocolError::InvalidFrameCount);
    }
    if !(100..=1000).contains(&delay_ms) {
        return Err(ProtocolError::InvalidDelay);
    }
    if frames.iter().any(|pixels| pixels.len() != WIDTH * HEIGHT) {
        return Err(ProtocolError::InvalidPixelCount);
    }

    let mut wire = vec![0; frames.len() * FRAME_LEN];
    for (index, group) in wire.chunks_exact_mut(GROUP_LEN).enumerate() {
        group[0] = category;
        group[2] = (index * 4) as u8;
        group[3..5].copy_from_slice(&delay_ms.to_be_bytes());

        let pixels = frames[index / 2];
        let top = (index % 2) * 16 * WIDTH;
        let rows = &pixels[top..top + 16 * WIDTH];
        for (y, row) in rows.chunks_exact(WIDTH).enumerate() {
            let bit = 1 << (y % 8);
            for (x, &pixel) in row.iter().enumerate() {
                if pixel == 0 {
                    continue;
                }
                // The first eight rows in each group wrap ten columns left.
                let col = if y < 8 {
                    (x + WIDTH - 10) % WIDTH
                } else {
                    WIDTH + x
                };
                group[GROUP_HEADER + col] |= bit;
            }
        }
    }
    Ok(wire)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn request_vectors_and_payload_limits() {
        let mut expected = [0; 64];
        expected[..8].copy_from_slice(&[0x2e, 0xaa, 0xec, 0xe7, 0, 1, 0, 0x7e]);
        assert_eq!(frame(0xe7, &[0]), Ok(expected));
        assert_eq!(
            &frame(0xee, &[]).unwrap()[..7],
            &[0x2e, 0xaa, 0xec, 0xee, 0, 0, 0x84]
        );
        let max = frame(0xff, &[0xff; 57]).unwrap();
        assert_eq!(max[5], 57);
        assert_eq!(&max[6..63], &[0xff; 57]);
        assert_eq!(max[63], 0x95);
        assert_eq!(frame(0, &[0; 58]), Err(ProtocolError::PayloadTooLong));
    }

    #[test]
    fn reply_tags_empty_payload_and_nonzero_padding() {
        let mut reply = [0xff; 64];
        reply[..7].copy_from_slice(&[0x2f, 0xbb, 0xec, 0xee, 0, 0, 0x95]);
        assert!(decode(0xee, &reply).unwrap().is_empty());
        for (tag, sum) in [(0xbb, 0x8f), (0xcc, 0xa0)] {
            reply[..8].copy_from_slice(&[0x2f, tag, 0xec, 0xe7, 0, 1, 0, sum]);
            assert_eq!(decode(0xe7, &reply).unwrap(), &[0]);
        }
        reply[..6].copy_from_slice(&[0x2f, 0xbb, 0xec, 0xff, 0, 57]);
        reply[6..63].fill(0xff);
        reply[63] = 0xa6;
        assert_eq!(decode(0xff, &reply).unwrap(), &[0xff; 57]);
    }

    #[test]
    fn malformed_replies_are_rejected_before_slicing() {
        for len in (0..64).chain([65]) {
            assert_eq!(
                decode(0, &vec![0; len]),
                Err(ProtocolError::InvalidReportLength)
            );
        }
        let mut reply = [0; 64];
        reply[..8].copy_from_slice(&[0x2f, 0xbb, 0xec, 0xe7, 0, 1, 0, 0x8f]);
        assert_eq!(
            decode(0xee, &reply),
            Err(ProtocolError::UnexpectedOperation)
        );
        for i in [0, 1, 2, 4] {
            let mut bad = reply;
            bad[i] ^= 1;
            assert_eq!(decode(0xe7, &bad), Err(ProtocolError::InvalidReplyHeader));
        }
        for i in [6, 7] {
            let mut bad = reply;
            bad[i] ^= 1;
            assert_eq!(decode(0xe7, &bad), Err(ProtocolError::ChecksumMismatch));
        }
        for len in [58, 255] {
            reply[5] = len;
            assert_eq!(decode(0xe7, &reply), Err(ProtocolError::PayloadTooLong));
        }
    }

    #[test]
    fn two_frame_golden_vector_matches_csharp_layout() {
        let mut page = [0; 8192];
        for i in [10, 2048, 8191] {
            page[i] = 1;
        }
        let wire = encode(&[&page, &page], 2, 250).unwrap();
        let mut expected = vec![0; 2128];
        for (offset, seq) in [(0, 0), (532, 4), (1064, 8), (1596, 12)] {
            expected[offset..offset + 5].copy_from_slice(&[2, 0, seq, 0, 250]);
        }
        for offset in [0, 1064] {
            expected[offset + 20] = 1;
            expected[offset + 276] = 1;
            expected[offset + 1063] = 128;
        }
        assert_eq!(wire, expected);
    }

    #[test]
    fn wrap_and_bit_order_apply_per_group() {
        let mut page = [0; 8192];
        for y in [0, 7, 16, 23] {
            page[y * 256] = 255;
            page[y * 256 + 9] = 2;
        }
        let wire = encode(&[&page], 1, 100).unwrap();
        for group in wire.chunks_exact(532) {
            assert_eq!(group[20 + 246], 0x81);
            assert_eq!(group[20 + 255], 0x81);
            assert_eq!(group[20..].iter().filter(|&&b| b != 0).count(), 2);
        }
    }

    #[test]
    fn eight_frames_preserve_order_and_big_endian_delay() {
        let dark = [0; 8192];
        let lit = [1; 8192];
        let mut frames: [&[u8]; 8] = [&dark; 8];
        frames[7] = &lit;
        let wire = encode(&frames, 7, 1000).unwrap();
        assert_eq!(wire.len(), 8512);
        for (index, group) in wire.chunks_exact(532).enumerate() {
            assert_eq!(&group[..5], &[7, 0, index as u8 * 4, 3, 232]);
            assert_eq!(&group[5..20], &[0; 15]);
            let fill = if index < 14 { 0 } else { 255 };
            assert!(group[20..].iter().all(|&byte| byte == fill));
        }
    }

    #[test]
    fn invalid_animation_inputs_are_rejected() {
        let page: &[u8] = &[0; 8192];
        for cat in [0, 8] {
            assert_eq!(
                encode(&[page], cat, 100),
                Err(ProtocolError::InvalidCategory)
            );
        }
        for delay in [99, 1001] {
            assert_eq!(encode(&[page], 1, delay), Err(ProtocolError::InvalidDelay));
        }
        assert_eq!(encode(&[], 1, 100), Err(ProtocolError::InvalidFrameCount));
        assert_eq!(
            encode(&[page; 9], 1, 100),
            Err(ProtocolError::InvalidFrameCount)
        );
        for bad in [&page[..8191], &[0; 8193][..]] {
            assert_eq!(
                encode(&[page, bad], 1, 100),
                Err(ProtocolError::InvalidPixelCount)
            );
        }
    }
}
