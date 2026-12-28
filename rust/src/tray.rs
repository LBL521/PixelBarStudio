//! Native tray. Serial USB operations, independent of media queries and the UI.
#![cfg_attr(windows, windows_subsystem = "windows")]
#![deny(unsafe_op_in_unsafe_fn)]

#[cfg(windows)]
mod agent;
#[cfg(windows)]
mod app;
#[cfg(windows)]
mod device;
#[cfg(windows)]
mod editor;
#[cfg(windows)]
mod music;
#[cfg(windows)]
mod settings;
#[cfg(windows)]
mod tray_ui;
#[cfg(windows)]
mod worker;

#[cfg(windows)]
fn run() -> Result<(), &'static str> {
    use app::Panel;
    use std::{
        sync::{mpsc, Arc, Mutex},
        thread,
        time::Duration,
    };
    use windows_sys::{
        core::w,
        Win32::UI::WindowsAndMessaging::{FindWindowW, PostMessageW, WM_APP},
    };
    let args: Vec<_> = std::env::args().skip(1).collect();
    let (config, local, stop) = settings::parse(args)?;
    let name: Vec<u16> = r"Local\PixelBarRustA160.Tray"
        .encode_utf16()
        .chain([0])
        .collect();
    let Some(_instance) = device::reserve(&name).map_err(|_| "无法检查托盘实例")? else {
        if stop.is_none() {
            // SAFETY: send a value-only event to our existing window. Never
            // broadcast to unrelated windows if the first instance is starting.
            unsafe {
                let win = FindWindowW(w!("PixelBarRustAlphaTray"), w!("PixelBar Rust Alpha"));
                if !win.is_null() {
                    PostMessageW(win, WM_APP + 5, 0, 0);
                }
            }
        }
        return Ok(());
    };
    let shared = Arc::new(Mutex::new(Panel::new(config)));
    let updates = shared.clone();
    let (tx, rx) = mpsc::sync_channel(1);
    let handle = thread::Builder::new()
        .name("a160-controller".into())
        .spawn(move || worker::run(updates, rx, local))
        .map_err(|_| "无法创建读取线程")?;
    // The UI owns the only sender. Dropping it wakes a sleeping worker and
    // allows an in-flight overlapped transfer to be drained before exit.
    let result = tray_ui::run(shared.clone(), tx, stop);
    // The normal cancellation path drains the outstanding I/O. A broken driver
    // must not leave an invisible process holding the single-instance lock.
    let until = std::time::Instant::now() + Duration::from_secs(6);
    while !handle.is_finished() && std::time::Instant::now() < until {
        thread::sleep(Duration::from_millis(10));
    }
    let cleanup = if handle.is_finished() {
        handle.join().map_err(|_| "设备线程提前结束")?
    } else {
        Err("设备没有及时响应，请检查音箱显示和灯光。")
    };
    if stop.is_some() {
        use std::io::Write;
        let summary = shared.lock().unwrap_or_else(|e| e.into_inner()).details();
        let _ = writeln!(std::io::stdout(), "{summary}");
    }
    result.and(cleanup)
}

#[cfg(windows)]
fn main() -> std::process::ExitCode {
    if let Err(error) = run() {
        if std::env::args_os().any(|s| s == "--for-seconds") {
            eprintln!("{error}");
            return std::process::ExitCode::FAILURE;
        }
        use windows_sys::{
            core::w,
            Win32::UI::WindowsAndMessaging::{MessageBoxW, MB_ICONWARNING, MB_OK},
        };
        let msg: Vec<u16> = error.encode_utf16().chain([0]).collect();
        // SAFETY: both strings are NUL-terminated and live until the call returns.
        unsafe {
            MessageBoxW(
                std::ptr::null_mut(),
                msg.as_ptr(),
                w!("PixelBar Rust"),
                MB_OK | MB_ICONWARNING,
            );
        }
        return std::process::ExitCode::FAILURE;
    }
    std::process::ExitCode::SUCCESS
}
#[cfg(not(windows))]
fn main() -> std::process::ExitCode {
    eprintln!("Windows only");
    std::process::ExitCode::FAILURE
}
