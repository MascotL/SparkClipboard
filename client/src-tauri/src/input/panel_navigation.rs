//! Low-level keyboard hook for the non-activating clipboard panel.
//!
//! The panel deliberately stays `focusable = false`, so the WebView never
//! receives ordinary keyboard events. A small explicit whitelist is
//! intercepted at the OS level and forwarded to the clipboard WebView. All
//! other keys keep going to the application that owns the real text cursor.
//! A successful event delivery consumes the key; a failed delivery passes it
//! through so the user never loses input.

use std::{
    collections::HashSet,
    sync::{
        atomic::{AtomicBool, Ordering},
        Mutex, OnceLock,
    },
};

use tauri::{AppHandle, Emitter};
use windows::Win32::Foundation::LRESULT;
use windows::Win32::UI::WindowsAndMessaging::{
    CallNextHookEx, HHOOK, KBDLLHOOKSTRUCT, SetWindowsHookExW, UnhookWindowsHookEx, WH_KEYBOARD_LL,
    WM_KEYDOWN, WM_KEYUP, WM_SYSKEYDOWN, WM_SYSKEYUP,
};
use windows::Win32::UI::Input::KeyboardAndMouse::GetAsyncKeyState;

use super::bindings::{ConfiguredBinding, NavigationAction};
use super::NavigationEvent;

static ENABLED: AtomicBool = AtomicBool::new(false);
static KEYBOARD_HOOK: Mutex<Option<isize>> = Mutex::new(None);
static CONSUMED_NAVIGATION_KEYS: Mutex<Option<HashSet<u32>>> = Mutex::new(None);
static BINDING_INDEX: OnceLock<Mutex<Option<Vec<ConfiguredBinding>>>> = OnceLock::new();
static APP: OnceLock<AppHandle> = OnceLock::new();

pub fn apply_bindings(bindings: Vec<ConfiguredBinding>) -> Result<(), String> {
    if bindings.is_empty() {
        return Err("Panel navigation bindings must not be empty.".to_string());
    }
    *BINDING_INDEX
        .get_or_init(|| Mutex::new(None))
        .lock()
        .map_err(|_| "Panel navigation binding state is unavailable.".to_string())? = Some(bindings);
    Ok(())
}

pub fn enable(app: &AppHandle) -> Result<(), String> {
    let _ = APP.set(app.clone());
    ENABLED.store(true, Ordering::Release);

    let bindings_ready = BINDING_INDEX
        .get()
        .and_then(|index| index.lock().ok())
        .is_some_and(|index| index.is_some());
    let mut keyboard_hook = KEYBOARD_HOOK
        .lock()
        .map_err(|_| "Keyboard hook state is unavailable.".to_string())?;
    if bindings_ready && keyboard_hook.is_none() {
        let installed = unsafe { SetWindowsHookExW(WH_KEYBOARD_LL, Some(keyboard_hook_callback), None, 0) }
            .map_err(|error| format!("Unable to install clipboard navigation hook: {error}"))?;
        *keyboard_hook = Some(installed.0 as isize);
    } else if !bindings_ready {
        eprintln!("SparkClipboard input: panel navigation bindings not loaded; keyboard hook stays disabled.");
    }
    Ok(())
}

pub fn disable() {
    ENABLED.store(false, Ordering::Release);
    if let Ok(mut keys) = CONSUMED_NAVIGATION_KEYS.lock() {
        *keys = None;
    }
    remove_hook(&KEYBOARD_HOOK, "clipboard navigation");
}

fn remove_hook(slot: &Mutex<Option<isize>>, name: &str) {
    let Ok(mut hook) = slot.lock() else {
        return;
    };
    let Some(value) = hook.take() else {
        return;
    };
    if let Err(error) = unsafe { UnhookWindowsHookEx(HHOOK(value as *mut _)) } {
        eprintln!("Unable to remove {name} hook: {error}");
    }
}

unsafe extern "system" fn keyboard_hook_callback(code: i32, wparam: windows::Win32::Foundation::WPARAM, lparam: windows::Win32::Foundation::LPARAM) -> windows::Win32::Foundation::LRESULT {
    if code < 0 || !ENABLED.load(Ordering::Acquire) {
        return unsafe { CallNextHookEx(None, code, wparam, lparam) };
    }

    let message = wparam.0 as u32;
    let is_key_down = match message {
        WM_KEYDOWN | WM_SYSKEYDOWN => true,
        WM_KEYUP | WM_SYSKEYUP => false,
        _ => return unsafe { CallNextHookEx(None, code, wparam, lparam) },
    };
    let keyboard = unsafe { &*(lparam.0 as *const KBDLLHOOKSTRUCT) };
    if is_key_down {
        let Some(action) = configured_navigation_action(keyboard.vkCode) else {
            return unsafe { CallNextHookEx(None, code, wparam, lparam) };
        };
        let repeat = CONSUMED_NAVIGATION_KEYS
            .lock()
            .ok()
            .map(|mut keys| keys.get_or_insert_with(HashSet::new).insert(keyboard.vkCode) == false)
            .unwrap_or(false);
        if let Some(app) = APP.get() {
            if app
                .emit_to(
                    "clipboard",
                    "clipboard-navigation",
                    NavigationEvent {
                        action,
                        repeat,
                        source: "keyboard",
                    },
                )
                .is_ok()
            {
                eprintln!("navigation matched action={action:?} repeat={repeat} target=clipboard delivered=true");
                return LRESULT(1);
            }
            eprintln!("navigation matched action={action:?} target=clipboard delivered=false; passing key through");
        }
        if let Ok(mut keys) = CONSUMED_NAVIGATION_KEYS.lock() {
            if let Some(keys) = keys.as_mut() {
                keys.remove(&keyboard.vkCode);
            }
        }
        return unsafe { CallNextHookEx(None, code, wparam, lparam) };
    }

    if let Ok(mut keys) = CONSUMED_NAVIGATION_KEYS.lock() {
        if let Some(keys) = keys.as_mut() {
            if keys.remove(&keyboard.vkCode) {
                return LRESULT(1);
            }
        }
    }
    unsafe { CallNextHookEx(None, code, wparam, lparam) }
}

fn configured_navigation_action(vk: u32) -> Option<NavigationAction> {
    let shift = unsafe { GetAsyncKeyState(0x10) } < 0;
    let ctrl = unsafe { GetAsyncKeyState(0x11) } < 0;
    let alt = unsafe { GetAsyncKeyState(0x12) } < 0;
    if let Some(index) = BINDING_INDEX
        .get()
        .and_then(|slot| slot.lock().ok())
        .and_then(|bindings| bindings.clone())
    {
        return index
            .into_iter()
            .find(|binding| binding.key == vk && binding.shift == shift && binding.ctrl == ctrl && binding.alt == alt)
            .map(|binding| binding.action);
    }
    None
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn bindings_are_atomically_replaced() {
        apply_bindings(vec![ConfiguredBinding {
            key: 0x28,
            shift: false,
            ctrl: false,
            alt: false,
            action: NavigationAction::MoveNext,
        }])
        .unwrap();
        let stored = BINDING_INDEX.get().unwrap().lock().unwrap().clone().unwrap();
        assert_eq!(stored.len(), 1);
        assert_eq!(stored[0].key, 0x28);
    }
}
