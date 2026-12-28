//! Native Windows notification icon. All window and shell calls stay on the UI thread.
use pixelbar_core::monitor::Status;
use std::{
    cell::{Cell, RefCell},
    ptr::{null, null_mut},
    rc::Rc,
    sync::{mpsc::SyncSender, Arc, Mutex},
    time::Duration,
};
use windows_sys::{
    core::w,
    Win32::{
        Foundation::{HINSTANCE, HWND, LPARAM, LRESULT, POINT, WPARAM},
        System::LibraryLoader::GetModuleHandleW,
        UI::{
            Shell::{
                Shell_NotifyIconW, NIF_ICON, NIF_MESSAGE, NIF_TIP, NIM_ADD, NIM_DELETE, NIM_MODIFY,
                NOTIFYICONDATAW,
            },
            WindowsAndMessaging::*,
        },
    },
};

const CLASS: *const u16 = w!("PixelBarRustAlphaTray");
const ICON_EVENT: u32 = WM_APP + 4;
const DETAILS: u32 = WM_APP + 5;
const REFRESH: u32 = WM_APP + 6;
const UPDATE_TIMER: usize = 1;
const QUIT_TIMER: usize = 2;

struct Icon(HICON);

impl Icon {
    fn new(instance: HINSTANCE, online: bool) -> Result<Self, &'static str> {
        // 16 logical pixels doubled for high-DPI taskbars. The connected
        // icon has turquoise meter bars, the idle icon a short amber signal.
        let mut mask = [0xff_u8; 32 * 4];
        let mut pixels = [0_u32; 32 * 32];
        let levels = if online { [2, 4, 6, 3, 2] } else { [1; 5] };
        for y in 0..32_usize {
            for x in 0..32_usize {
                let (col, row) = (x / 2, y / 2);
                let dx = col.min(15 - col);
                let dy = row.min(15 - row);
                if dx + dy < 2 {
                    continue;
                }
                let i = col.saturating_sub(1) / 3;
                let bar = dx > 0 && col % 3 != 0 && dy + levels[i] >= 8;
                let color = match (bar, online) {
                    (false, _) => 0xff101e35,
                    (true, false) => 0xffffbc57,
                    (true, true) => [0xff60d6ff, 0xff53f3df, 0xffb7fff4, 0xff53f3df, 0xff60d6ff][i],
                };
                mask[y * 4 + x / 8] &= !(0x80 >> (x % 8));
                pixels[y * 32 + x] = color;
            }
        }
        // SAFETY: CreateIcon copies the 1-bit mask and the 32-bit BGRA image.
        // Each bitmap contains exactly 32 aligned scanlines.
        let icon = unsafe {
            CreateIcon(
                instance,
                32,
                32,
                1,
                32,
                mask.as_ptr(),
                pixels.as_ptr().cast(),
            )
        };
        if icon.is_null() {
            Err("无法创建 PixelBar 托盘图标")
        } else {
            Ok(Self(icon))
        }
    }
}
impl Drop for Icon {
    fn drop(&mut self) {
        // SAFETY: only owned CreateIcon handles reach this destructor.
        unsafe {
            DestroyIcon(self.0);
        }
    }
}

struct Tray {
    hwnd: HWND,
    status: Arc<Mutex<Status>>,
    refresh: SyncSender<()>,
    ready: Icon,
    waiting: Icon,
    restart: u32,
    last: RefCell<Option<(bool, String)>>,
    modal: Cell<bool>,
    closed: Cell<bool>,
}

// A nested window procedure (popup menu, dialog, Explorer callback) receives
// its own Rc. No exclusive borrow or status lock spans a call into user32.
thread_local! {
    static TRAY: RefCell<Option<Rc<Tray>>> = const { RefCell::new(None) };
}

impl Tray {
    fn snapshot(&self) -> Status {
        self.status
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .clone()
    }

    fn shell_data(&self) -> NOTIFYICONDATAW {
        NOTIFYICONDATAW {
            cbSize: size_of::<NOTIFYICONDATAW>() as u32,
            hWnd: self.hwnd,
            uID: 1,
            ..Default::default()
        }
    }

    fn update(&self) {
        if self.closed.get() {
            return;
        }
        let status = self.snapshot();
        let next = (status.connected(), status.tooltip());
        if self.last.borrow().as_ref() == Some(&next) {
            return;
        }
        let mut tip = [0u16; 128];
        for (slot, unit) in tip[..127].iter_mut().zip(next.1.encode_utf16()) {
            *slot = unit;
        }
        if (0xd800..=0xdbff).contains(&tip[126]) {
            tip[126] = 0;
        }
        let data = NOTIFYICONDATAW {
            uFlags: NIF_ICON | NIF_MESSAGE | NIF_TIP,
            uCallbackMessage: ICON_EVENT,
            hIcon: if next.0 { self.ready.0 } else { self.waiting.0 },
            szTip: tip,
            ..self.shell_data()
        };
        let add = self.last.borrow().is_none();
        // SAFETY: fixed-size inline tooltip and owned icons outlive the shell call.
        // Retry if Explorer was unavailable or a taskbar restart raced this update.
        let ok = unsafe {
            if add {
                Shell_NotifyIconW(NIM_ADD, &data) != 0 || Shell_NotifyIconW(NIM_MODIFY, &data) != 0
            } else {
                Shell_NotifyIconW(NIM_MODIFY, &data) != 0
            }
        };
        self.last.replace(ok.then_some(next));
    }

    fn details(&self) {
        if self.closed.get() || self.modal.replace(true) {
            return;
        }
        let text: Vec<u16> = self
            .snapshot()
            .details()
            .encode_utf16()
            .chain([0])
            .collect();
        // SAFETY: the terminated string is valid for the entire modal call.
        unsafe {
            MessageBoxW(
                self.hwnd,
                text.as_ptr(),
                w!("PixelBar Rust · A160 状态"),
                MB_OK | MB_ICONINFORMATION | MB_SETFOREGROUND,
            );
        }
        self.modal.set(false);
    }

    fn menu(&self) {
        if self.closed.get() || self.modal.replace(true) {
            return;
        }
        let label = if self.snapshot().connected() {
            w!("Halo A160    ·    已连接")
        } else {
            w!("Halo A160    ·    等待连接")
        };
        // SAFETY: strings are static. DestroyMenu always follows a successful
        // creation. TPM_RETURNCMD keeps the command scoped to this popup.
        unsafe {
            let mut p = POINT::default();
            let menu = CreatePopupMenu();
            if !menu.is_null() {
                AppendMenuW(menu, MF_GRAYED | MF_STRING, 0, label);
                AppendMenuW(menu, MF_SEPARATOR, 0, null());
                AppendMenuW(menu, MF_STRING, 1, w!("查看设备状态(&S)"));
                AppendMenuW(menu, MF_STRING, 2, w!("立即刷新(&R)"));
                AppendMenuW(menu, MF_SEPARATOR, 0, null());
                AppendMenuW(menu, MF_STRING, 3, w!("退出 Rust 监视器(&X)"));
                if GetCursorPos(&mut p) != 0 {
                    SetForegroundWindow(self.hwnd);
                    let choice = TrackPopupMenu(
                        menu,
                        TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY,
                        p.x,
                        p.y,
                        0,
                        self.hwnd,
                        null(),
                    );
                    if !self.closed.get() {
                        PostMessageW(self.hwnd, WM_NULL, 0, 0);
                        let command = match choice {
                            1 => DETAILS,
                            2 => REFRESH,
                            3 => WM_CLOSE,
                            _ => WM_NULL,
                        };
                        if command != WM_NULL {
                            PostMessageW(self.hwnd, command, 0, 0);
                        }
                    }
                }
                DestroyMenu(menu);
            }
        }
        self.modal.set(false);
    }
}

unsafe extern "system" fn window_proc(hwnd: HWND, msg: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    let tray = TRAY.with(|cell| cell.borrow().clone());
    if let Some(ui) = tray.filter(|ui| ui.hwnd == hwnd) {
        match msg {
            WM_DESTROY => {
                ui.closed.set(true);
                // SAFETY: HWND is still valid during WM_DESTROY. Kill both
                // timers before returning control to the message loop.
                unsafe {
                    KillTimer(hwnd, UPDATE_TIMER);
                    KillTimer(hwnd, QUIT_TIMER);
                    Shell_NotifyIconW(NIM_DELETE, &ui.shell_data());
                    PostQuitMessage(0);
                }
            }
            WM_TIMER if wp == QUIT_TIMER => {
                // SAFETY: asynchronous close is handled by DefWindowProcW.
                unsafe {
                    PostMessageW(hwnd, WM_CLOSE, 0, 0);
                }
            }
            WM_TIMER if wp == UPDATE_TIMER => ui.update(),
            DETAILS => ui.details(),
            REFRESH => {
                let _ = ui.refresh.try_send(());
            }
            ICON_EVENT if wp == 1 => match lp as u32 {
                WM_LBUTTONUP => ui.details(),
                WM_RBUTTONUP => ui.menu(),
                _ => (),
            },
            m if m == ui.restart && m != 0 => {
                ui.last.replace(None);
                ui.update();
            }
            // SAFETY: pass through the original system arguments.
            _ => return unsafe { DefWindowProcW(hwnd, msg, wp, lp) },
        }
        return 0;
    }
    // SAFETY: window creation messages precede thread-local state installation.
    unsafe { DefWindowProcW(hwnd, msg, wp, lp) }
}

pub fn run(
    shared: Arc<Mutex<Status>>,
    refresh: SyncSender<()>,
    quit_after: Option<Duration>,
) -> Result<(), &'static str> {
    // SAFETY: the current module lives for the duration of the process.
    let instance = unsafe { GetModuleHandleW(null()) };
    let ready = Icon::new(instance, true)?;
    let waiting = Icon::new(instance, false)?;
    let class = WNDCLASSW {
        hInstance: instance,
        lpszClassName: CLASS,
        lpfnWndProc: Some(window_proc),
        ..Default::default()
    };
    // SAFETY: this thread owns the class, top-level hidden window and message
    // loop. A regular window receives TaskbarCreated broadcasts. HWND_MESSAGE
    // windows cannot. All handles are released before the thread exits.
    unsafe {
        if RegisterClassW(&class) == 0 {
            return Err("无法注册托盘窗口");
        }
        let hwnd = CreateWindowExW(
            WS_EX_TOOLWINDOW,
            CLASS,
            w!("PixelBar Rust Alpha"),
            WS_POPUP,
            0,
            0,
            0,
            0,
            null_mut(),
            null_mut(),
            instance,
            null(),
        );
        if hwnd.is_null() {
            UnregisterClassW(CLASS, instance);
            return Err("无法创建托盘窗口");
        }
        let ui = Rc::new(Tray {
            hwnd,
            status: shared,
            refresh,
            ready,
            waiting,
            restart: RegisterWindowMessageW(w!("TaskbarCreated")),
            last: RefCell::new(None),
            modal: Cell::new(false),
            closed: Cell::new(false),
        });
        TRAY.with(|cell| cell.replace(Some(ui.clone())));
        let mut result = Ok(());
        let stop_ms = quit_after.map(|d| d.as_millis().clamp(10, i32::MAX as u128) as u32);
        if SetTimer(hwnd, UPDATE_TIMER, 2000, None) == 0
            || stop_ms.is_some_and(|t| SetTimer(hwnd, QUIT_TIMER, t, None) == 0)
        {
            result = Err("无法创建托盘定时器");
        } else {
            ui.update();
            let mut msg = MSG::default();
            loop {
                let n = GetMessageW(&mut msg, null_mut(), 0, 0);
                if n <= 0 {
                    if n < 0 {
                        result = Err("托盘消息循环异常");
                    }
                    break;
                }
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
        }
        if !ui.closed.get() {
            DestroyWindow(hwnd);
        }
        TRAY.with(|cell| cell.take());
        UnregisterClassW(CLASS, instance);
        result
    }
}
