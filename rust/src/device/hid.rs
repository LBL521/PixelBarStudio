//! A160 status queries. All I/O uses a fresh shared handle, never a settings command.
use pixelbar_core::{
    monitor::{Fault, Snapshot},
    protocol,
};
use std::{
    mem::{size_of, size_of_val},
    os::windows::io::{AsRawHandle, FromRawHandle, OwnedHandle},
    ptr::{null, null_mut},
    time::{Duration, Instant},
};
use windows_sys::{
    core::GUID,
    Win32::{
        Devices::{
            DeviceAndDriverInstallation::{
                CM_Get_Device_Interface_ListW, CM_Get_Device_Interface_List_SizeW,
                CM_GET_DEVICE_INTERFACE_LIST_PRESENT, CR_BUFFER_SMALL, CR_SUCCESS,
            },
            HumanInterfaceDevice::{
                HidD_FreePreparsedData, HidD_GetAttributes, HidD_GetHidGuid, HidD_GetPreparsedData,
                HidD_GetProductString, HidP_GetCaps, HIDD_ATTRIBUTES, HIDP_CAPS,
                HIDP_STATUS_SUCCESS,
            },
        },
        Foundation::{
            GetLastError, ERROR_ACCESS_DENIED, ERROR_DEVICE_NOT_CONNECTED, ERROR_FILE_NOT_FOUND,
            ERROR_IO_PENDING, ERROR_PATH_NOT_FOUND, ERROR_SHARING_VIOLATION, GENERIC_READ,
            GENERIC_WRITE, INVALID_HANDLE_VALUE, WAIT_OBJECT_0, WAIT_TIMEOUT,
        },
        Storage::FileSystem::{
            CreateFileW, ReadFile, WriteFile, FILE_FLAG_OVERLAPPED, FILE_SHARE_READ,
            FILE_SHARE_WRITE, OPEN_EXISTING,
        },
        System::{
            Threading::{CreateEventW, WaitForSingleObject},
            IO::{CancelIoEx, GetOverlappedResult, OVERLAPPED},
        },
    },
};

type Report = [u8; 64];

#[repr(u8)]
#[derive(Clone, Copy)]
enum Query {
    Screen = 0xee,
    Lamp = 0x6a,
    Volume = 0x66,
}

fn fault(code: u32) -> Fault {
    match code {
        ERROR_FILE_NOT_FOUND | ERROR_PATH_NOT_FOUND | ERROR_DEVICE_NOT_CONNECTED => Fault::Missing,
        ERROR_ACCESS_DENIED | ERROR_SHARING_VIOLATION => Fault::Busy,
        _ => Fault::Io,
    }
}

// Compare ASCII markers directly in the UTF-16 interface list. Avoid allocating
// two temporary strings per unrelated HID device on each poll.
fn contains_ascii(wide: &[u16], marker: &[u8]) -> bool {
    !marker.is_empty()
        && wide.windows(marker.len()).any(|part| {
            part.iter()
                .zip(marker)
                .all(|(&unit, expected)| unit <= 127 && (unit as u8).eq_ignore_ascii_case(expected))
        })
}

fn select_path(list: &[u16]) -> Result<Vec<u16>, Fault> {
    let mut matches = list
        .split(|c| *c == 0)
        .take_while(|path| !path.is_empty())
        .filter(|path| contains_ascii(path, b"#vid_2d99&pid_a160&mi_04&col02#"));
    let path = matches.next().ok_or(Fault::Missing)?;
    if matches.next().is_some() {
        return Err(Fault::Multiple);
    }
    let mut path = path.to_vec();
    path.push(0);
    Ok(path)
}

fn device_path() -> Result<Vec<u16>, Fault> {
    let mut guid = GUID::from_u128(0);
    // SAFETY: writable GUID, size variable and UTF-16 buffer sized in code units.
    unsafe { HidD_GetHidGuid(&mut guid) };
    let flags = CM_GET_DEVICE_INTERFACE_LIST_PRESENT;
    for _ in 0..3 {
        let mut size = 0;
        if unsafe { CM_Get_Device_Interface_List_SizeW(&mut size, &guid, null(), flags) }
            != CR_SUCCESS
            || size > 1_048_576
        {
            return Err(Fault::Io);
        }
        if size < 2 {
            return Err(Fault::Missing);
        }
        let mut list = vec![0; size as usize];
        match unsafe {
            CM_Get_Device_Interface_ListW(&guid, null(), list.as_mut_ptr(), size, flags)
        } {
            CR_SUCCESS => return select_path(&list),
            CR_BUFFER_SMALL => continue, // A device arrived while enumerating.
            _ => return Err(Fault::Io),
        }
    }
    Err(Fault::Io)
}

fn open() -> Result<OwnedHandle, Fault> {
    let path = device_path()?;
    // SAFETY: path is NUL-terminated. OPEN_EXISTING creates no device, and
    // the successful handle is transferred to exactly one RAII owner.
    let file = unsafe {
        let h = CreateFileW(
            path.as_ptr(),
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            null(),
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED,
            null_mut(),
        );
        if h == INVALID_HANDLE_VALUE {
            return Err(fault(GetLastError()));
        }
        OwnedHandle::from_raw_handle(h)
    };
    let handle = file.as_raw_handle();
    let mut attributes = HIDD_ATTRIBUTES {
        Size: size_of::<HIDD_ATTRIBUTES>() as u32,
        ..Default::default()
    };
    let mut name = [0u16; 256];
    let mut data = 0;
    let mut caps = HIDP_CAPS::default();
    // SAFETY: all output buffers are live and correctly sized. Preparsed data
    // belongs to HID and is freed immediately even if the caps query fails.
    unsafe {
        if !HidD_GetAttributes(handle, &mut attributes)
            || !HidD_GetProductString(handle, name.as_mut_ptr().cast(), size_of_val(&name) as u32)
            || !HidD_GetPreparsedData(handle, &mut data)
        {
            return Err(Fault::Io);
        }
        let status = HidP_GetCaps(data, &mut caps);
        HidD_FreePreparsedData(data);
        if status != HIDP_STATUS_SUCCESS {
            return Err(Fault::Mismatch);
        }
    }
    let product = &name[..name.iter().position(|c| *c == 0).unwrap_or(name.len())];
    if attributes.VendorID != 0x2d99
        || attributes.ProductID != 0xa160
        || !contains_ascii(product, b"pixelbar")
        || (caps.Usage, caps.UsagePage) != (1, 0xff14)
        || (caps.InputReportByteLength, caps.OutputReportByteLength) != (64, 64)
    {
        return Err(Fault::Mismatch);
    }
    Ok(file)
}

// No generic outbound data: the only possible writes are the three empty queries.
fn transfer(file: &OwnedHandle, send: Option<Query>, deadline: Instant) -> Result<Report, Fault> {
    if Instant::now() >= deadline {
        return Err(Fault::Timeout);
    }
    let mut bytes = match send {
        Some(op) => protocol::frame(op as u8, &[]).map_err(|_| Fault::Invalid)?,
        None => [0; 64],
    };
    let handle = file.as_raw_handle();
    // SAFETY: this operation owns a fresh unnamed manual-reset event.
    let event = unsafe {
        let h = CreateEventW(null(), 1, 0, null());
        if h.is_null() {
            return Err(Fault::Io);
        }
        OwnedHandle::from_raw_handle(h)
    };
    let mut info = OVERLAPPED {
        hEvent: event.as_raw_handle(),
        ..Default::default()
    };
    let op = &raw mut info;
    let mut count = 0;
    // SAFETY: the buffer and OVERLAPPED stay at fixed addresses until the OS
    // completes the request. No access to either while a transfer is pending.
    unsafe {
        let started = if send.is_some() {
            WriteFile(handle, bytes.as_ptr(), 64, null_mut(), op)
        } else {
            ReadFile(handle, bytes.as_mut_ptr(), 64, null_mut(), op)
        };
        if started == 0 {
            let code = GetLastError();
            if code != ERROR_IO_PENDING {
                return Err(fault(code));
            }
            let remaining = deadline.saturating_duration_since(Instant::now());
            let wait = WaitForSingleObject(event.as_raw_handle(), remaining.as_millis() as u32);
            if wait != WAIT_OBJECT_0 {
                // Cancel this request only. Cancellation is asynchronous; even
                // when it races a normal completion we must drain before return.
                CancelIoEx(handle, op);
                GetOverlappedResult(handle, op, &mut count, 1);
                return Err(if wait == WAIT_TIMEOUT {
                    Fault::Timeout
                } else {
                    Fault::Io
                });
            }
        }
        if GetOverlappedResult(handle, op, &mut count, 1) == 0 {
            return Err(fault(GetLastError()));
        }
    }
    if count != 64 {
        return Err(Fault::Invalid);
    }
    Ok(bytes)
}

fn query(file: &OwnedHandle, op: Query, deadline: Instant) -> Result<Vec<u8>, Fault> {
    transfer(file, Some(op), deadline)?;
    // A shared HID collection can also receive responses for another app.
    // Reject stale operations, bad lengths and bad checksums under one deadline.
    for _ in 0..32 {
        let reply = transfer(file, None, deadline)?;
        if let Ok(data) = protocol::decode(op as u8, &reply) {
            return Ok(data.to_vec());
        }
    }
    Err(Fault::Invalid)
}

pub(super) fn read() -> Result<Snapshot, Fault> {
    let file = open()?;
    let deadline = Instant::now() + Duration::from_millis(1500);
    let screen = query(&file, Query::Screen, deadline)?;
    let lamp = query(&file, Query::Lamp, deadline)?;
    let volume = query(&file, Query::Volume, deadline)?;
    Snapshot::parse(&screen, &lamp, &volume)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn only_one_matching_collection_can_be_opened() {
        let one = r"\\?\hid#VID_2D99&PID_A160&MI_04&Col02#test";
        let other = one.replace("Col02", "Col01");
        let list = |a: &str, b: &str| format!("{a}\0{b}\0\0").encode_utf16().collect::<Vec<_>>();
        assert_eq!(
            select_path(&list(&other, one)).unwrap(),
            format!("{one}\0").encode_utf16().collect::<Vec<_>>()
        );
        assert!(matches!(select_path(&list(one, one)), Err(Fault::Multiple)));
        assert!(matches!(
            select_path(&list(&other, &other)),
            Err(Fault::Missing)
        ));
        assert!(matches!(select_path(&[0, 0]), Err(Fault::Missing)));
    }
}
