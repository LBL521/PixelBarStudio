//! A one-shot status read. No long-lived handles or settings commands.
#![deny(unsafe_op_in_unsafe_fn)]
use std::process::ExitCode;

#[cfg(windows)]
#[allow(dead_code, unused_imports)]
mod device;

fn main() -> ExitCode {
    if std::env::args_os().len() != 1 {
        eprintln!("用法：pixelbar-probe.exe  （读取一次 A160 状态）");
        return ExitCode::from(2);
    }
    #[cfg(windows)]
    {
        let mut state = pixelbar_core::monitor::Status::default();
        match device::read() {
            Ok(data) => {
                state.record(Ok(data));
                println!("{}", state.details());
                ExitCode::SUCCESS
            }
            Err(error) => {
                eprintln!("A160 · {}。本次查询结束。", error.message());
                ExitCode::FAILURE
            }
        }
    }
    #[cfg(not(windows))]
    {
        eprintln!("A160 USB 查询需要 Windows。");
        ExitCode::FAILURE
    }
}
