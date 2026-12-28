//! Standard Win32 dialog. No WebView or secondary application.
use std::{cell::RefCell, ptr::null};
use windows_sys::{
    core::w,
    Win32::{
        Foundation::{HWND, LPARAM, WPARAM},
        System::LibraryLoader::GetModuleHandleW,
        UI::WindowsAndMessaging::*,
    },
};

type Words = [String; 5];
thread_local! {
    static EDIT:RefCell<Option<Words>>=const{RefCell::new(None)};
}
const LABELS: [&str; 5] = ["自定义文字", "Codex 待命", "工作中", "已完成", "已中止"];
fn z(s: &str) -> impl Iterator<Item = u16> + '_ {
    s.encode_utf16().chain([0])
}

fn template() -> Vec<u32> {
    // DLGTEMPLATE and each following DLGITEMTEMPLATE begin on DWORD boundaries.
    let style = WS_POPUP
        | WS_CAPTION
        | WS_SYSMENU
        | (DS_MODALFRAME | DS_CENTER | DS_SETFONT | DS_SETFOREGROUND) as u32;
    let mut buf = vec![
        style as u16,
        (style >> 16) as u16,
        0,
        0,
        13,
        0,
        0,
        279,
        160,
        0,
        0,
    ];
    buf.extend(z("PixelBar · 文字与 Codex 状态"));
    buf.push(9);
    buf.extend(z("Microsoft YaHei UI"));
    let mut item = |id: u16, class: u16, style: u32, rect: [u16; 4], text: &str| {
        if buf.len() % 2 == 1 {
            buf.push(0)
        }
        let ex = if class == 0x81 { WS_EX_CLIENTEDGE } else { 0 };
        let style = style | WS_CHILD | WS_VISIBLE;
        buf.extend([
            style as u16,
            (style >> 16) as u16,
            ex as u16,
            (ex >> 16) as u16,
        ]);
        buf.extend(rect);
        buf.extend([id, 0xffff, class]);
        buf.extend(z(text));
        buf.push(0);
    };
    for (n, label) in LABELS.iter().enumerate() {
        let y = 10 + 21 * n as u16;
        item(0xffff, 0x82, 0, [10, y + 2, 61, 14], label);
        item(
            101 + n as u16,
            0x81,
            WS_TABSTOP | ES_AUTOHSCROLL as u32,
            [72, y, 196, 15],
            "",
        );
    }
    item(
        0xffff,
        0x82,
        0,
        [10, 116, 260, 13],
        "长句每 3 秒换页。保存后，在托盘选择相应模式。",
    );
    item(
        IDOK as u16,
        0x80,
        WS_TABSTOP | BS_DEFPUSHBUTTON as u32,
        [156, 134, 53, 17],
        "保存",
    );
    item(
        IDCANCEL as u16,
        0x80,
        WS_TABSTOP,
        [215, 134, 53, 17],
        "取消",
    );
    if buf.len() % 2 == 1 {
        buf.push(0)
    }
    buf.chunks_exact(2)
        .map(|p| u32::from(p[0]) | (u32::from(p[1]) << 16))
        .collect()
}

unsafe extern "system" fn dialog(hwnd: HWND, msg: u32, wp: WPARAM, _: LPARAM) -> isize {
    // SAFETY: Win32 owns the dialog and its children. All text is copied in
    // synchronous calls. No RefCell borrow survives a reentrant window call.
    unsafe {
        match (msg, (wp & 0xffff) as i32) {
            (WM_INITDIALOG, _) => {
                if let Some(lines) = EDIT.with(|e| e.borrow().clone()) {
                    for (i, s) in lines.iter().enumerate() {
                        let id = 101 + i as i32;
                        SendDlgItemMessageW(hwnd, id, 0x00c5, 256, 0); // EM_SETLIMITTEXT
                        SetDlgItemTextW(hwnd, id, z(s).collect::<Vec<_>>().as_ptr());
                    }
                }
                1
            }
            (WM_COMMAND, IDOK) => {
                let mut lines = Words::default();
                for (i, s) in lines.iter_mut().enumerate() {
                    let mut buf = [0u16; 257];
                    let count =
                        GetDlgItemTextW(hwnd, 101 + i as i32, buf.as_mut_ptr(), buf.len() as i32);
                    *s = String::from_utf16_lossy(&buf[..count as usize])
                        .trim()
                        .to_owned();
                    if !crate::settings::valid(s) {
                        MessageBoxW(
                            hwnd,
                            w!("每行至少需要一个可显示的文字或数字。"),
                            w!("请检查文字"),
                            MB_ICONWARNING,
                        );
                        return 1;
                    }
                }
                EDIT.with(|e| e.replace(Some(lines)));
                EndDialog(hwnd, IDOK as isize);
                1
            }
            (WM_COMMAND, IDCANCEL) | (WM_CLOSE, _) => {
                EndDialog(hwnd, IDCANCEL as isize);
                1
            }
            _ => 0,
        }
    }
}
#[cfg(test)]
#[test]
#[ignore = "native dialog smoke test, Windows desktop only"]
fn five_edit_controls_round_trip() {
    unsafe extern "system" fn test_proc(hwnd: HWND, msg: u32, wp: WPARAM, lp: LPARAM) -> isize {
        // SAFETY: forward the dialog's real WM_INITDIALOG. Test all five
        // controls before sending IDOK, so no validation warning can block CI.
        unsafe {
            let handled = dialog(hwnd, msg, wp, lp);
            if msg == WM_INITDIALOG {
                for id in 101..=105 {
                    if GetWindowTextLengthW(GetDlgItem(hwnd, id)) == 0 {
                        EndDialog(hwnd, -2);
                        return 1;
                    }
                }
                SetDlgItemTextW(hwnd, 104, w!("完成 ✓"));
                dialog(hwnd, WM_COMMAND, IDOK as usize, 0);
            }
            handled
        }
    }
    let tmpl = template();
    let mut lines = crate::settings::Config::default().words;
    EDIT.with(|e| e.replace(Some(lines.clone())));
    // SAFETY: This template and callback remain live for the modal call.
    let code = unsafe {
        DialogBoxIndirectParamW(
            GetModuleHandleW(null()),
            tmpl.as_ptr().cast(),
            std::ptr::null_mut(),
            Some(test_proc),
            0,
        )
    };
    assert_eq!(code, IDOK as isize);
    lines[3] = "完成 ✓".to_owned();
    assert_eq!(EDIT.with(|e| e.take()), Some(lines));
}

pub fn edit(parent: HWND, initial: Words) -> Option<Words> {
    let tmpl = template();
    EDIT.with(|e| e.replace(Some(initial)));
    // SAFETY: DWORD-aligned template remains valid until the modal call returns.
    let result = unsafe {
        DialogBoxIndirectParamW(
            GetModuleHandleW(null()),
            tmpl.as_ptr().cast(),
            parent,
            Some(dialog),
            0,
        )
    };
    let words = EDIT.with(|e| e.take());
    if result == IDOK as isize {
        words
    } else {
        None
    }
}
