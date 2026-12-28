//! Optional text endpoint only. Nothing except a positive numeric recording
//! ID is sent from the playback metadata. Each request owns its handles.
use super::{prepare, LookupResult, LIMIT};
use std::{
    ffi::c_void,
    ptr::{null, null_mut},
    sync::atomic::{AtomicBool, Ordering},
    time::{Duration, Instant},
};
use windows_sys::{core::w, Win32::Networking::WinHttp::*};

struct Handle(*mut c_void);
impl Handle {
    fn new(raw: *mut c_void) -> Result<Self, ()> {
        if raw.is_null() {
            Err(())
        } else {
            Ok(Self(raw))
        }
    }
}
impl Drop for Handle {
    fn drop(&mut self) {
        // SAFETY: each synchronous handle is closed once on its creating thread.
        unsafe {
            WinHttpCloseHandle(self.0);
        }
    }
}

fn decode(body: &[u8]) -> LookupResult {
    let json: serde_json::Value = serde_json::from_slice(body).map_err(|_| ())?;
    if json["code"].as_i64().is_some_and(|code| code != 200) {
        return Err(());
    }
    let Some(original) = json["lrc"]["lyric"].as_str() else {
        if json["nolyric"] == true || json["uncollected"] == true {
            return Ok(None);
        }
        return Err(());
    };
    Ok(prepare(original, json["tlyric"]["lyric"].as_str()))
}

pub(super) fn lookup(id: i64, cancel: &AtomicBool) -> LookupResult {
    let start = Instant::now();
    let expired = || cancel.load(Ordering::Relaxed) || start.elapsed() >= Duration::from_secs(6);
    if id <= 0 || expired() {
        return Err(());
    }
    let path: Vec<u16> = format!("/api/song/lyric?id={id}&lv=-1&kv=-1&tv=-1\0")
        .encode_utf16()
        .collect();
    // SAFETY: strings are UTF-16 NUL terminated, synchronous requests borrow
    // buffers only during their calls, and parents outlive their child handles.
    unsafe {
        let session = Handle::new(WinHttpOpen(
            w!("PixelBarPocket/3"),
            WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY,
            null(),
            null(),
            0,
        ))?;
        if WinHttpSetTimeouts(session.0, 1500, 2000, 2000, 2500) == 0 {
            return Err(());
        }
        let connection = Handle::new(WinHttpConnect(session.0, w!("music.163.com"), 443, 0))?;
        let request = Handle::new(WinHttpOpenRequest(
            connection.0,
            w!("GET"),
            path.as_ptr(),
            null(),
            w!("https://music.163.com/"),
            null(),
            WINHTTP_FLAG_SECURE,
        ))?;
        let disabled = WINHTTP_DISABLE_COOKIES | WINHTTP_DISABLE_REDIRECTS;
        if WinHttpSetOption(
            request.0,
            WINHTTP_OPTION_DISABLE_FEATURE,
            (&raw const disabled).cast(),
            4,
        ) == 0
            || expired()
            || WinHttpSendRequest(request.0, null(), 0, null(), 0, 0, 0) == 0
            || expired()
            || WinHttpReceiveResponse(request.0, null_mut()) == 0
        {
            return Err(());
        }
        let mut status = 0u32;
        let mut size = 4;
        if WinHttpQueryHeaders(
            request.0,
            WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
            null(),
            (&raw mut status).cast(),
            &mut size,
            null_mut(),
        ) == 0
            || status != 200
        {
            return Err(());
        }
        let mut body = Vec::new();
        let mut buffer = [0u8; 8192];
        while !expired() {
            let mut read = 0;
            if WinHttpReadData(
                request.0,
                buffer.as_mut_ptr().cast(),
                buffer.len() as u32,
                &mut read,
            ) == 0
            {
                return Err(());
            }
            if read == 0 {
                if expired() {
                    break;
                }
                return decode(&body);
            }
            if body.len() + read as usize > LIMIT {
                return Err(());
            }
            body.extend_from_slice(&buffer[..read as usize]);
        }
    }
    Err(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use pixelbar_core::lyrics::Language;

    #[test]
    fn decode_accepts_only_timed_text_and_distinguishes_failures() {
        assert!(decode(br#"{"code":503}"#).is_err());
        assert!(decode(br#"{"nolyric":true}"#).unwrap().is_none());
        assert!(decode(br#"{"lrc":{"lyric":"plain"}}"#).unwrap().is_none());
        let fixture=br#"{"code":200,"lrc":{"lyric":"[00:01.0]alpha\n[00:03.0]beta"},"tlyric":{"lyric":"[00:00.7]A\n[00:03.5]B"}}"#;
        let timed = decode(fixture).unwrap().unwrap();
        assert_eq!(
            timed
                .page(1000, 9000, Language::Translation, false)
                .unwrap()
                .display,
            "A"
        );
        assert_eq!(
            timed
                .page(3000, 9000, Language::Translation, false)
                .unwrap()
                .display,
            "beta"
        );
    }
}
