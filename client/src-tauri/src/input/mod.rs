//! Unified desktop input module.
//!
//! Responsibilities:
//! - parse and validate persisted input bindings (Worker is the fact owner);
//! - register/unregister global shortcuts (host actions such as toggling the
//!   clipboard panel);
//! - install/uninstall the non-activating panel navigation hook;
//! - install/uninstall the outside-click hide hook while the panel is visible.

pub mod bindings;
pub mod global_shortcuts;
pub mod outside_click;
pub mod panel_navigation;

use std::sync::{Arc, Mutex, OnceLock};

use serde::Serialize;
use serde_json::Value;
use tauri::AppHandle;

pub use bindings::NavigationAction;

#[derive(Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct NavigationEvent {
    pub action: NavigationAction,
    pub repeat: bool,
    pub source: &'static str,
}

static MAIN_THREAD_ID: OnceLock<std::thread::ThreadId> = OnceLock::new();

/// Captures the Win32 message-loop thread (Tauri's main thread) during setup.
/// Low-level Windows hooks must be installed and uninstalled on that thread:
/// their callbacks are dispatched by its message loop, never by a tokio worker.
pub fn remember_main_thread() {
    let _ = MAIN_THREAD_ID.set(std::thread::current().id());
}

pub(crate) fn run_on_main_thread_or_self<F>(app: &AppHandle, f: F) -> Result<(), String>
where
    F: FnOnce() + Send + 'static,
{
    let is_main_thread = MAIN_THREAD_ID
        .get()
        .is_some_and(|id| *id == std::thread::current().id());
    if is_main_thread {
        f();
        return Ok(());
    }
    app.run_on_main_thread(f).map_err(|error| error.to_string())
}

/// Atomically applies the full input DTO. A failed global-shortcut
/// registration keeps the previous successful registration; navigation
/// bindings are still applied so the panel never loses its keyboard path.
pub fn apply_input_bindings(app: &AppHandle, value: &Value) -> Result<(), String> {
    let parsed = bindings::parse_input_bindings(value)?;
    let navigation_error = panel_navigation::apply_bindings(parsed.panel_navigation);
    let shortcut_error = global_shortcuts::apply(app, &parsed.global_toggle_clipboard_panel);
    match (navigation_error, shortcut_error) {
        (Err(navigation), Err(shortcut)) => Err(format!("{navigation}; {shortcut}")),
        (Err(navigation), Ok(())) => Err(navigation),
        (Ok(()), Err(shortcut)) => Err(shortcut),
        (Ok(()), Ok(())) => Ok(()),
    }
}

/// Enables the panel navigation keyboard hook (idempotent).
pub fn enable_navigation(app: &AppHandle) -> Result<(), String> {
    let app_for_closure = app.clone();
    let result = Arc::new(Mutex::new(None::<Result<(), String>>));
    let captured = Arc::clone(&result);
    run_on_main_thread_or_self(app, move || {
        *captured.lock().unwrap() = Some(panel_navigation::enable(&app_for_closure));
    })?;
    let outcome = result.lock().unwrap().take().unwrap_or(Ok(()));
    outcome
}

pub fn disable_navigation() {
    panel_navigation::disable();
}

/// Enables the outside-click mouse hook (idempotent; its own thread pumps
/// messages, so the calling thread does not matter).
pub fn enable_outside_click(app: &AppHandle) -> Result<(), String> {
    let app_for_closure = app.clone();
    let result = Arc::new(Mutex::new(None::<Result<(), String>>));
    let captured = Arc::clone(&result);
    run_on_main_thread_or_self(app, move || {
        *captured.lock().unwrap() = Some(outside_click::enable(&app_for_closure));
    })?;
    let outcome = result.lock().unwrap().take().unwrap_or(Ok(()));
    outcome
}

pub fn disable_outside_click() {
    outside_click::disable();
}
