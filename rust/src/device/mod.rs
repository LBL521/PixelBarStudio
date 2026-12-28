//! Windows I/O boundary for the guarded scene controller and one-shot status probe.
mod control;
mod hid;
pub(crate) use control::{Controller, Display, Outcome};

use pixelbar_core::monitor::{Fault, Snapshot};
use std::os::windows::io::{FromRawHandle, OwnedHandle};
use windows_sys::Win32::{
    Foundation::{GetLastError, ERROR_ALREADY_EXISTS},
    System::Threading::CreateMutexW,
};

/// Keeping the handle alive reserves the name. No thread owns the mutex.
pub(super) fn reserve(name: &[u16]) -> Result<Option<OwnedHandle>, Fault> {
    if name.last() != Some(&0) {
        return Err(Fault::Invalid);
    }
    // SAFETY: the name is terminated, no security attributes are supplied,
    // and each resulting non-null handle has exactly one owner.
    unsafe {
        let raw = CreateMutexW(std::ptr::null(), 0, name.as_ptr());
        let err = GetLastError();
        if raw.is_null() {
            return Err(Fault::Busy);
        }
        let handle = OwnedHandle::from_raw_handle(raw);
        Ok((err != ERROR_ALREADY_EXISTS).then_some(handle))
    }
}

fn transaction() -> Result<OwnedHandle, Fault> {
    let guard: Vec<u16> = r"Local\PixelBarRustA160.Query"
        .encode_utf16()
        .chain([0])
        .collect();
    reserve(&guard)?.ok_or(Fault::Busy)
}

pub(super) fn read() -> Result<Snapshot, Fault> {
    let _lock = transaction()?;
    hid::read()
}
