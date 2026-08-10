//! Keeps Windows' resize capability while delegating resize hit testing to the
//! CSS-drawn frame in the WebView.
//!
//! Tauri creates a `TAURI_DRAG_RESIZE_BORDERS` child for every undecorated,
//! resizable Windows window. That child owns the physical outer edge, which is
//! outside this application's 10px transparent CSS padding. Remove that child
//! and turn physical-edge hit tests into client hits; the DOM handles then call
//! Tauri's official `startResizeDragging` API to start the native operation.

use tauri::WebviewWindow;
use windows::{
    core::w,
    Win32::{
        Foundation::{HWND, LPARAM, LRESULT, WPARAM},
        UI::{
            Shell::{DefSubclassProc, RemoveWindowSubclass, SetWindowSubclass},
            WindowsAndMessaging::{DestroyWindow, FindWindowExW, HTCLIENT, WM_NCDESTROY, WM_NCHITTEST},
        },
    },
};

const SUBCLASS_ID: usize = 0x5350_4152;

pub fn install(window: &WebviewWindow) -> Result<(), String> {
    let hwnd = window.hwnd().map_err(|error| error.to_string())?;

    unsafe {
        // This is Tauri Runtime Wry's own border overlay, not the WebView.
        // It is safe to skip when a future runtime changes the child name.
        if let Ok(tauri_border) = FindWindowExW(
            Some(hwnd),
            None,
            w!("TAURI_DRAG_RESIZE_BORDERS"),
            w!("TAURI_DRAG_RESIZE_WINDOW"),
        ) {
            let _ = DestroyWindow(tauri_border);
        }

        if !SetWindowSubclass(hwnd, Some(visual_resize_guard_proc), SUBCLASS_ID, 0).as_bool() {
            return Err(windows::core::Error::from_win32().to_string());
        }
    }

    Ok(())
}

unsafe extern "system" fn visual_resize_guard_proc(
    hwnd: HWND,
    msg: u32,
    wparam: WPARAM,
    lparam: LPARAM,
    _: usize,
    _: usize,
) -> LRESULT {
    match msg {
        // Do not let Tao assign a resize cursor to the physical native edge.
        // The DOM owns visual hit testing and starts the actual native resize.
        WM_NCHITTEST => return LRESULT(HTCLIENT as isize),
        WM_NCDESTROY => {
            let _ = RemoveWindowSubclass(hwnd, Some(visual_resize_guard_proc), SUBCLASS_ID);
        }
        _ => {}
    }

    DefSubclassProc(hwnd, msg, wparam, lparam)
}
