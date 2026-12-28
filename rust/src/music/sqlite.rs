//! Narrow, read-only access to the system SQLite API shared by the local index readers.
use std::{
    ffi::{c_void, CString},
    path::Path,
    ptr::{null, null_mut},
    sync::OnceLock,
    time::{Duration, Instant},
};
use windows_sys::{
    core::w,
    Win32::{
        Foundation::FreeLibrary,
        System::LibraryLoader::{GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_SYSTEM32},
    },
};

type Handle = *mut c_void;

// Resolve only from System32, independent of the working directory and PATH.
// The system library is optional on older Windows installations.
macro_rules! sqlite_api {
    ($($field:ident : $name:ident ($($arg:ty),*) -> $result:ty),+ $(,)?) => {
        struct Api {
            $($field: unsafe extern "C" fn($($arg),*) -> $result),+
        }
        impl Api {
            fn get() -> Option<&'static Self> {
                static API: OnceLock<Option<Api>> = OnceLock::new();
                API.get_or_init(|| {
                    // SAFETY: All entries below use SQLite's UTF-8 cdecl API signatures.
                    // A successful load pins the module for the process lifetime.
                    unsafe {
                        let module = LoadLibraryExW(w!("winsqlite3.dll"), null_mut(), LOAD_LIBRARY_SEARCH_SYSTEM32);
                        if module.is_null() {return None;}
                        let api = (|| Some(Api {
                            $($field: std::mem::transmute::<unsafe extern "system" fn() -> isize,
                                unsafe extern "C" fn($($arg),*) -> $result>(
                                GetProcAddress(module,concat!(stringify!($name),"\0").as_ptr())?
                            )),+
                        }))();
                        if api.is_none(){ FreeLibrary(module); }
                        api
                    }
                }).as_ref()
            }
        }
    }
}
type Progress = Option<unsafe extern "C" fn(Handle) -> i32>;
type Destructor = Option<unsafe extern "C" fn(Handle)>;
sqlite_api! {
    open: sqlite3_open_v2(*const i8, *mut Handle, i32, *const i8) -> i32,
    close: sqlite3_close(Handle) -> i32,
    prepare: sqlite3_prepare_v2(Handle,*const i8,i32,*mut Handle,*mut *const i8) -> i32,
    bind: sqlite3_bind_text(Handle,i32,*const i8,i32,Destructor) -> i32,
    step: sqlite3_step(Handle) -> i32,
    finalize: sqlite3_finalize(Handle) -> i32,
    text: sqlite3_column_text(Handle,i32) -> *const u8,
    bytes: sqlite3_column_bytes(Handle,i32) -> i32,
    int64: sqlite3_column_int64(Handle,i32) -> i64,
    progress: sqlite3_progress_handler(Handle,i32,Progress,Handle) -> (),
}

pub(crate) struct Db {
    api: &'static Api,
    raw: Handle,
}
struct Statement<'d> {
    db: &'d Db,
    raw: Handle,
}
pub(crate) struct Row<'a>(&'a Statement<'a>);

impl Drop for Db {
    fn drop(&mut self) {
        // SAFETY: All statements borrow the database, so are dropped before it.
        unsafe {
            (self.api.close)(self.raw);
        }
    }
}
impl Drop for Statement<'_> {
    fn drop(&mut self) {
        // SAFETY: Finalize exactly once while the optional binding is still alive.
        unsafe {
            (self.db.api.finalize)(self.raw);
        }
    }
}

unsafe extern "C" fn expired(context: Handle) -> i32 {
    // SAFETY: context is the local clock installed by Db::query. Callbacks
    // execute on the calling thread while the database is in use.
    let clock = unsafe { &*context.cast::<Instant>() };
    i32::from(clock.elapsed() >= Duration::from_millis(120))
}

impl Db {
    pub(crate) fn open(path: &Path) -> Option<Self> {
        let api = Api::get()?;
        let filename = CString::new(path.to_str()?).ok()?;
        let mut raw = null_mut();
        // SAFETY: path is NUL terminated; SQLite may allocate a handle even on error.
        let result = unsafe { (api.open)(filename.as_ptr(), &mut raw, 1, null()) }; // SQLITE_OPEN_READONLY
        if raw.is_null() {
            return None;
        }
        let db = Self { api, raw };
        (result == 0).then_some(db)
    }

    pub(crate) fn query(
        &self,
        sql: &str,
        parameter: Option<&str>,
        mut visit: impl FnMut(&Row<'_>) -> Option<()>,
    ) -> Option<()> {
        let sql = CString::new(sql).ok()?;
        let mut stmt = null_mut();
        let mut clock = Instant::now();
        struct Reset<'a>(&'a Db);
        impl Drop for Reset<'_> {
            fn drop(&mut self) {
                // SAFETY: remove the callback before dropping the clock it points to.
                unsafe {
                    (self.0.api.progress)(self.0.raw, 0, None, null_mut());
                }
            }
        }
        // SAFETY: SQL is terminated; the clock stays in this stack frame throughout.
        // Enforce a time budget for scans if a client database lacks an index.
        unsafe {
            (self.api.progress)(self.raw, 5000, Some(expired), (&raw mut clock).cast());
        }
        let _reset = Reset(self);
        if unsafe { (self.api.prepare)(self.raw, sql.as_ptr(), -1, &mut stmt, null_mut()) } != 0
            || stmt.is_null()
        {
            return None;
        }
        let statement = Statement {
            db: self,
            raw: stmt,
        };
        if let Some(value) = parameter {
            let len = i32::try_from(value.len()).ok()?;
            // SAFETY: SQLITE_STATIC. The input string outlives statement finalization.
            if unsafe { (self.api.bind)(stmt, 1, value.as_ptr().cast(), len, None) } != 0 {
                return None;
            }
        }
        loop {
            // SAFETY: stmt belongs to statement and remains valid until function exit.
            match unsafe { (self.api.step)(stmt) } {
                100 => visit(&Row(&statement))?,
                101 => return Some(()),
                _ => return None,
            }
        }
    }
}

impl Row<'_> {
    pub(crate) fn text(&self, idx: i32) -> Option<String> {
        // SAFETY: the row is valid only during the callback; copy before the next step.
        unsafe {
            let api = self.0.db.api;
            let ptr = (api.text)(self.0.raw, idx);
            if ptr.is_null() {
                return None;
            }
            let len = (api.bytes)(self.0.raw, idx);
            if !(0..=262_144).contains(&len) {
                return None;
            }
            std::str::from_utf8(std::slice::from_raw_parts(ptr, len as usize))
                .ok()
                .map(str::to_owned)
        }
    }
    pub(super) fn i64(&self, idx: i32) -> i64 {
        // SAFETY: same row lifetime as text().
        unsafe { (self.0.db.api.int64)(self.0.raw, idx) }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn system_sqlite_binds_unicode_and_survives_query_errors() {
        let db = Db::open(Path::new(":memory:")).expect("Windows system SQLite");
        assert!(db
            .query("SELECT no_such_column", None, |_| Some(()))
            .is_none());
        let mut got = None;
        db.query("SELECT ?1, 9123456789", Some("星空'🙂"), |r| {
            got = Some((r.text(0)?, r.i64(1)));
            Some(())
        })
        .unwrap();
        assert_eq!(got, Some(("星空'🙂".to_owned(), 9_123_456_789)));
    }
}
