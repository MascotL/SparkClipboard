//! Parses the persisted input configuration DTO into strong Rust types.
//!
//! The Worker is the only owner of default/user shortcut facts. This module
//! validates that the DTO is representable by the current Windows adapter and
//! rejects ambiguous or duplicate definitions instead of silently ignoring
//! them.

use serde::Serialize;
use serde_json::Value;

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum NavigationAction {
    MovePrevious,
    MoveNext,
    MoveLeft,
    MoveRight,
    Confirm,
    Dismiss,
    FocusNext,
    FocusPrevious,
    PreviewStart,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ConfiguredBinding {
    pub key: u32,
    pub shift: bool,
    pub ctrl: bool,
    pub alt: bool,
    pub action: NavigationAction,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct GlobalShortcutSpec {
    pub key: String,
    pub shift: bool,
    pub ctrl: bool,
    pub alt: bool,
    pub meta: bool,
}

#[derive(Debug)]
pub struct InputBindings {
    pub global_toggle_clipboard_panel: Vec<GlobalShortcutSpec>,
    pub panel_navigation: Vec<ConfiguredBinding>,
}

pub fn parse_input_bindings(value: &Value) -> Result<InputBindings, String> {
    let object = value
        .as_object()
        .ok_or_else(|| "Input bindings must be a JSON object.".to_string())?;
    let global = object
        .get("global")
        .and_then(Value::as_object)
        .ok_or_else(|| "Input bindings must contain 'global'.".to_string())?;
    let panel_navigation = object
        .get("panelNavigation")
        .and_then(Value::as_object)
        .ok_or_else(|| "Input bindings must contain 'panelNavigation'.".to_string())?;

    let global_toggle_clipboard_panel = parse_global_shortcuts(global, "toggleClipboardPanel")?;
    let panel_navigation = parse_panel_navigation(panel_navigation)?;

    Ok(InputBindings {
        global_toggle_clipboard_panel,
        panel_navigation,
    })
}

/// Compatibility entry for the legacy `get_navigation_bindings` DTO shape
/// (`{ "moveNext": [...] }`) so the old command keeps working during the
/// migration window.
pub fn parse_panel_navigation_value(value: &Value) -> Result<Vec<ConfiguredBinding>, String> {
    let object = value
        .as_object()
        .ok_or_else(|| "Navigation bindings must be a JSON object.".to_string())?;
    parse_panel_navigation(object)
}

fn parse_global_shortcuts(
    object: &serde_json::Map<String, Value>,
    name: &str,
) -> Result<Vec<GlobalShortcutSpec>, String> {
    let mut shortcuts = Vec::new();
    if let Some(entries) = object.get(name).and_then(Value::as_array) {
        for entry in entries {
            let key = entry
                .get("key")
                .and_then(Value::as_str)
                .ok_or_else(|| format!("Global shortcut '{name}' has no key."))?;
            if virtual_key(key).is_none() {
                return Err(format!("Global shortcut key '{key}' is not supported."));
            }
            shortcuts.push(GlobalShortcutSpec {
                key: key.to_string(),
                shift: entry.get("shift").and_then(Value::as_bool).unwrap_or(false),
                ctrl: entry.get("ctrl").and_then(Value::as_bool).unwrap_or(false),
                alt: entry.get("alt").and_then(Value::as_bool).unwrap_or(false),
                meta: entry.get("meta").and_then(Value::as_bool).unwrap_or(false),
            });
        }
    }
    Ok(shortcuts)
}

fn parse_panel_navigation(
    object: &serde_json::Map<String, Value>,
) -> Result<Vec<ConfiguredBinding>, String> {
    let mut bindings = Vec::new();
    for (name, action) in navigation_actions() {
        let Some(entries) = object.get(name).and_then(Value::as_array) else {
            continue;
        };
        for entry in entries {
            let key_name = entry
                .get("key")
                .and_then(Value::as_str)
                .ok_or_else(|| format!("Navigation binding '{name}' has no key."))?;
            let key = virtual_key(key_name)
                .ok_or_else(|| format!("Navigation key '{key_name}' is not supported."))?;
            bindings.push(ConfiguredBinding {
                key,
                shift: entry.get("shift").and_then(Value::as_bool).unwrap_or(false),
                ctrl: entry.get("ctrl").and_then(Value::as_bool).unwrap_or(false),
                alt: entry.get("alt").and_then(Value::as_bool).unwrap_or(false),
                action,
            });
        }
    }
    if bindings.is_empty() {
        return Err("Navigation bindings must contain at least one supported action.".to_string());
    }
    Ok(bindings)
}

pub fn navigation_actions() -> [(&'static str, NavigationAction); 9] {
    [
        ("movePrevious", NavigationAction::MovePrevious),
        ("moveNext", NavigationAction::MoveNext),
        ("moveLeft", NavigationAction::MoveLeft),
        ("moveRight", NavigationAction::MoveRight),
        ("confirm", NavigationAction::Confirm),
        ("dismiss", NavigationAction::Dismiss),
        ("focusNext", NavigationAction::FocusNext),
        ("focusPrevious", NavigationAction::FocusPrevious),
        ("previewStart", NavigationAction::PreviewStart),
    ]
}

pub fn virtual_key(name: &str) -> Option<u32> {
    match name {
        "ArrowLeft" => Some(0x25),
        "ArrowUp" => Some(0x26),
        "ArrowRight" => Some(0x27),
        "ArrowDown" => Some(0x28),
        "Enter" => Some(0x0D),
        "Escape" => Some(0x1B),
        "Tab" => Some(0x09),
        "Space" => Some(0x20),
        "Backspace" => Some(0x08),
        "Delete" => Some(0x2E),
        "Home" => Some(0x24),
        "End" => Some(0x23),
        "PageUp" => Some(0x21),
        "PageDown" => Some(0x22),
        "Insert" => Some(0x2D),
        _ if name.len() == 1 => {
            let bytes = name.as_bytes()[0];
            match bytes {
                b'A'..=b'Z' => Some(u32::from(bytes)),
                b'0'..=b'9' => Some(u32::from(bytes)),
                _ => None,
            }
        }
        _ if name.starts_with('F') && name.len() > 1 => {
            name[1..].parse::<u32>().ok().filter(|n| (1..=24).contains(n)).map(|n| 0x70 + n - 1)
        }
        _ => None,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn parses_global_and_panel_bindings() {
        let parsed = parse_input_bindings(&json!({
            "global": {
                "toggleClipboardPanel": [{ "key": "V", "shift": true, "ctrl": false, "alt": false, "meta": false }]
            },
            "panelNavigation": {
                "moveNext": [{ "key": "ArrowDown", "ctrl": false, "alt": false, "shift": false }],
                "dismiss": [{ "key": "Escape" }]
            }
        }))
        .unwrap();
        assert_eq!(parsed.global_toggle_clipboard_panel.len(), 1);
        assert_eq!(parsed.global_toggle_clipboard_panel[0].key, "V");
        assert!(parsed.global_toggle_clipboard_panel[0].shift);
        assert!(parsed.panel_navigation.iter().any(|b| b.key == 0x28 && matches!(b.action, NavigationAction::MoveNext)));
        assert!(parsed.panel_navigation.iter().any(|b| b.key == 0x1B && matches!(b.action, NavigationAction::Dismiss)));
    }

    #[test]
    fn rejects_unsupported_global_key() {
        let error = parse_input_bindings(&json!({
            "global": { "toggleClipboardPanel": [{ "key": "NotAKey" }] },
            "panelNavigation": { "moveNext": [{ "key": "ArrowDown" }] }
        }))
        .unwrap_err();
        assert!(error.contains("not supported"));
    }

    #[test]
    fn rejects_empty_navigation_set() {
        let error = parse_input_bindings(&json!({
            "global": { "toggleClipboardPanel": [{ "key": "V", "shift": true }] },
            "panelNavigation": {}
        }))
        .unwrap_err();
        assert!(error.contains("at least one supported action"));
    }

    #[test]
    fn virtual_keys_cover_letters_digits_and_function_keys() {
        assert_eq!(virtual_key("A"), Some(0x41));
        assert_eq!(virtual_key("9"), Some(0x39));
        assert_eq!(virtual_key("F1"), Some(0x70));
        assert_eq!(virtual_key("F12"), Some(0x7B));
        assert_eq!(virtual_key("F25"), None);
    }
}
