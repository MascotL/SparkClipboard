//! Outside-click dismissal hook.
//!
//! The hook runs on one long-lived dedicated thread with a Win32 message
//! pump, spawned on the first enable. enable/disable only flip an atomic
//! switch, so there is no thread teardown race and re-enabling always works.
//! Dismissal decisions belong to `window_manager::handle_outside_click`;
//! this module only reports clicks.

use std::sync::{
    atomic::{AtomicBool, Ordering},
    OnceLock,
};

use tauri::AppHandle;
use windows::Win32::Foundation::{LPARAM, LRESULT, WPARAM};
use windows::Win32::UI::WindowsAndMessaging::{
    CallNextHookEx, GetMessageW, SetWindowsHookExW, UnhookWindowsHookEx, MSG, MSLLHOOKSTRUCT, WH_MOUSE_LL,
    WM_LBUTTONDOWN, WM_MBUTTONDOWN, WM_RBUTTONDOWN,
};

static ENABLED: AtomicBool = AtomicBool::new(false);
static THREAD_SPAWNED: AtomicBool = AtomicBool::new(false);
static APP: OnceLock<AppHandle> = OnceLock::new();

pub fn enable(app: &AppHandle) -> Result<(), String> {
    let _ = APP.set(app.clone());
    ENABLED.store(true, Ordering::Release);

    if THREAD_SPAWNED.swap(true, Ordering::AcqRel) {
        return Ok(());
    }

    std::thread::Builder::new()
        .name("sparkclipboard-outside-click".to_string())
        .spawn(|| unsafe {
            let hook = match SetWindowsHookExW(WH_MOUSE_LL, Some(hook_proc), None, 0) {
                Ok(hook) => hook,
                Err(error) => {
                    eprintln!("Unable to install clipboard outside-click hook: {error}");
                    return;
                }
            };
            let mut message = MSG::default();
            while GetMessageW(&mut message, None, 0, 0).0 > 0 {}
            let _ = UnhookWindowsHookEx(hook);
        })
        .map_err(|error| format!("Unable to spawn outside-click hook thread: {error}"))?;
    Ok(())
}

pub fn disable() {
    // The hook thread stays alive; only the processing switch is turned off.
    ENABLED.store(false, Ordering::Release);
}

unsafe extern "system" fn hook_proc(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    if code < 0 || !ENABLED.load(Ordering::Acquire) {
        return unsafe { CallNextHookEx(None, code, wparam, lparam) };
    }
    if !matches!(wparam.0 as u32, WM_LBUTTONDOWN | WM_RBUTTONDOWN | WM_MBUTTONDOWN) {
        return unsafe { CallNextHookEx(None, code, wparam, lparam) };
    }
    let Some(app) = APP.get() else {
        return unsafe { CallNextHookEx(None, code, wparam, lparam) };
    };
    let mouse = unsafe { &*(lparam.0 as *const MSLLHOOKSTRUCT) };
    let app_outer = app.clone();
    let app_inner = app.clone();
    // Never consume the click; the target application receives it normally.
    let _ = app_outer.run_on_main_thread(move || {
        crate::window_manager::handle_outside_click(&app_inner, mouse.pt.x, mouse.pt.y);
    });
    unsafe { CallNextHookEx(None, code, wparam, lparam) }
}
