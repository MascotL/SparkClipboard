//! Global shortcut registration for host actions.
//!
//! Only global (host-level) shortcuts are registered through the official
//! Tauri plugin. Registration is atomic: a failed re-registration keeps the
//! previously successful set and reports HOTKEY_CONFLICT to the caller so the
//! user is never left with a silently missing shortcut.

use std::sync::Mutex;

use tauri::{AppHandle, Manager};
use tauri_plugin_global_shortcut::{Code, GlobalShortcutExt, Modifiers, Shortcut, ShortcutState};

use super::bindings::GlobalShortcutSpec;

static REGISTERED: Mutex<Vec<Shortcut>> = Mutex::new(Vec::new());

pub fn apply(app: &AppHandle, specs: &[GlobalShortcutSpec]) -> Result<(), String> {
    let shortcuts = specs
        .iter()
        .map(to_shortcut)
        .collect::<Result<Vec<_>, String>>()?;

    let mut guard = REGISTERED
        .lock()
        .map_err(|_| "Global shortcut state is unavailable.".to_string())?;
    for previous in std::mem::take(&mut *guard) {
        let _ = app.global_shortcut().unregister(previous);
    }

    let mut registered = Vec::with_capacity(shortcuts.len());
    for shortcut in shortcuts {
        let handler = |app: &AppHandle, _shortcut: &Shortcut, event: tauri_plugin_global_shortcut::ShortcutEvent| {
            if event.state() == ShortcutState::Pressed {
                let worker = app.state::<crate::worker_client::WorkerClient>().inner().clone();
                let app = app.clone();
                tauri::async_runtime::spawn(async move {
                    if let Err(error) = crate::window_manager::toggle_clipboard(&app, &worker).await {
                        eprintln!("SparkClipboard input: global shortcut toggle failed: {error}");
                    }
                });
            }
        };
        if app.global_shortcut().on_shortcut(shortcut.clone(), handler).is_err() {
            for fresh in registered {
                let _ = app.global_shortcut().unregister(fresh);
            }
            return Err("HOTKEY_CONFLICT: a configured global shortcut is already registered by another application.".to_string());
        }
        registered.push(shortcut);
    }
    *guard = registered;
    Ok(())
}

fn to_shortcut(spec: &GlobalShortcutSpec) -> Result<Shortcut, String> {
    let mut modifiers = Modifiers::empty();
    if spec.shift {
        modifiers |= Modifiers::SHIFT;
    }
    if spec.ctrl {
        modifiers |= Modifiers::CONTROL;
    }
    if spec.alt {
        modifiers |= Modifiers::ALT;
    }
    if spec.meta {
        modifiers |= Modifiers::SUPER;
    }
    let code = code_from_key(&spec.key)
        .ok_or_else(|| format!("Global shortcut key '{}' is not supported.", spec.key))?;
    Ok(Shortcut::new(Some(modifiers), code))
}

fn code_from_key(key: &str) -> Option<Code> {
    match key {
        "A" => Some(Code::KeyA),
        "B" => Some(Code::KeyB),
        "C" => Some(Code::KeyC),
        "D" => Some(Code::KeyD),
        "E" => Some(Code::KeyE),
        "F" => Some(Code::KeyF),
        "G" => Some(Code::KeyG),
        "H" => Some(Code::KeyH),
        "I" => Some(Code::KeyI),
        "J" => Some(Code::KeyJ),
        "K" => Some(Code::KeyK),
        "L" => Some(Code::KeyL),
        "M" => Some(Code::KeyM),
        "N" => Some(Code::KeyN),
        "O" => Some(Code::KeyO),
        "P" => Some(Code::KeyP),
        "Q" => Some(Code::KeyQ),
        "R" => Some(Code::KeyR),
        "S" => Some(Code::KeyS),
        "T" => Some(Code::KeyT),
        "U" => Some(Code::KeyU),
        "V" => Some(Code::KeyV),
        "W" => Some(Code::KeyW),
        "X" => Some(Code::KeyX),
        "Y" => Some(Code::KeyY),
        "Z" => Some(Code::KeyZ),
        "0" => Some(Code::Digit0),
        "1" => Some(Code::Digit1),
        "2" => Some(Code::Digit2),
        "3" => Some(Code::Digit3),
        "4" => Some(Code::Digit4),
        "5" => Some(Code::Digit5),
        "6" => Some(Code::Digit6),
        "7" => Some(Code::Digit7),
        "8" => Some(Code::Digit8),
        "9" => Some(Code::Digit9),
        "F1" => Some(Code::F1),
        "F2" => Some(Code::F2),
        "F3" => Some(Code::F3),
        "F4" => Some(Code::F4),
        "F5" => Some(Code::F5),
        "F6" => Some(Code::F6),
        "F7" => Some(Code::F7),
        "F8" => Some(Code::F8),
        "F9" => Some(Code::F9),
        "F10" => Some(Code::F10),
        "F11" => Some(Code::F11),
        "F12" => Some(Code::F12),
        "F13" => Some(Code::F13),
        "F14" => Some(Code::F14),
        "F15" => Some(Code::F15),
        "F16" => Some(Code::F16),
        "F17" => Some(Code::F17),
        "F18" => Some(Code::F18),
        "F19" => Some(Code::F19),
        "F20" => Some(Code::F20),
        "F21" => Some(Code::F21),
        "F22" => Some(Code::F22),
        "F23" => Some(Code::F23),
        "F24" => Some(Code::F24),
        "ArrowUp" => Some(Code::ArrowUp),
        "ArrowDown" => Some(Code::ArrowDown),
        "ArrowLeft" => Some(Code::ArrowLeft),
        "ArrowRight" => Some(Code::ArrowRight),
        "Enter" => Some(Code::Enter),
        "Escape" => Some(Code::Escape),
        "Tab" => Some(Code::Tab),
        "Space" => Some(Code::Space),
        "Backspace" => Some(Code::Backspace),
        "Delete" => Some(Code::Delete),
        "Home" => Some(Code::Home),
        "End" => Some(Code::End),
        "PageUp" => Some(Code::PageUp),
        "PageDown" => Some(Code::PageDown),
        "Insert" => Some(Code::Insert),
        _ => None,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn shortcut_spec_maps_to_plugin_shortcut() {
        let spec = GlobalShortcutSpec {
            key: "V".to_string(),
            shift: true,
            ctrl: false,
            alt: false,
            meta: false,
        };
        let shortcut = to_shortcut(&spec).unwrap();
        assert_eq!(shortcut.key, Code::KeyV);
        assert!(shortcut.mods.contains(Modifiers::SHIFT));
        assert!(!shortcut.mods.contains(Modifiers::CONTROL));
    }

    #[test]
    fn rejects_unsupported_key() {
        let spec = GlobalShortcutSpec {
            key: "NotAKey".to_string(),
            shift: false,
            ctrl: false,
            alt: false,
            meta: false,
        };
        assert!(to_shortcut(&spec).is_err());
    }
}
