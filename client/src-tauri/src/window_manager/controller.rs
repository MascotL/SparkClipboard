//! Central window orchestration: one show/hide/toggle entry per label, one
//! state source, explicit parent-child cascading, and priority-ordered
//! outside-click dismissal (tray -> context menu -> tray menu -> clipboard).

use std::sync::atomic::Ordering;
use std::sync::Mutex;
use std::time::{Duration, Instant};

use serde_json::json;
use tauri::{AppHandle, Emitter, Manager, PhysicalPosition, WebviewWindow};
#[cfg(windows)]
use windows::Win32::Foundation::HWND;
#[cfg(windows)]
use windows::Win32::UI::WindowsAndMessaging::{
    GetForegroundWindow, IsWindow, SetForegroundWindow,
};

use crate::clipboard_presentation::{anchors, last_position, placement};
use crate::input;
use crate::worker_client::WorkerClient;

use super::labels::{CLIPBOARD, CONTEXT_MENU, MAIN, TRAY_MENU};
use super::state::WindowStateStore;

/// Clicks within this window after a tray interaction are treated as tray
/// clicks, never as outside clicks (prevents the tray icon from closing the
/// clipboard panel).
const TRAY_INTERACTION_WINDOW: Duration = Duration::from_millis(300);
static LAST_TRAY_INTERACTION: Mutex<Option<Instant>> = Mutex::new(None);

fn state(app: &AppHandle) -> tauri::State<'_, WindowStateStore> {
    app.state::<WindowStateStore>()
}

fn window(app: &AppHandle, label: &str) -> Result<WebviewWindow, String> {
    app.get_webview_window(label)
        .ok_or_else(|| format!("Window '{label}' is not configured."))
}

fn emit_visibility(app: &AppHandle, label: &str, visible: bool) {
    let _ = app.emit("window://visibility", json!({ "label": label, "visible": visible }));
}

fn point_in_window(app: &AppHandle, label: &str, x: i32, y: i32) -> bool {
    let Some(window) = app.get_webview_window(label) else {
        return false;
    };
    if !window.is_visible().unwrap_or(false) {
        return false;
    }
    let (Ok(position), Ok(size)) = (window.outer_position(), window.outer_size()) else {
        return false;
    };
    x >= position.x
        && x < position.x + size.width as i32
        && y >= position.y
        && y < position.y + size.height as i32
}

/// Called on every tray icon event so the following mouse hook click is never
/// mistaken for an outside click.
pub fn mark_tray_interaction() {
    if let Ok(mut guard) = LAST_TRAY_INTERACTION.lock() {
        *guard = Some(Instant::now());
    }
}

fn recently_tray_interacted() -> bool {
    LAST_TRAY_INTERACTION
        .lock()
        .ok()
        .and_then(|guard| *guard)
        .is_some_and(|at| at.elapsed() < TRAY_INTERACTION_WINDOW)
}

// ---------------------------------------------------------------------------
// Public entry points
// ---------------------------------------------------------------------------

pub fn show(app: &AppHandle, label: &str) -> Result<(), String> {
    match label {
        MAIN => show_main(app),
        TRAY_MENU => show_tray_menu_window(app),
        CONTEXT_MENU => show_context_menu_window(app),
        CLIPBOARD => Err("Clipboard panel needs placement preferences; use show_clipboard.".to_string()),
        _ => Err(format!("Unknown window label '{label}'.")),
    }
}

pub fn hide(app: &AppHandle, label: &str) -> Result<(), String> {
    match label {
        CLIPBOARD => hide_clipboard(app, true),
        TRAY_MENU => hide_tray_menu_window(app),
        CONTEXT_MENU => hide_context_menu_window(app),
        MAIN => hide_main(app),
        _ => Err(format!("Unknown window label '{label}'.")),
    }
}

pub async fn show_clipboard(app: &AppHandle, worker: &WorkerClient) -> Result<(), String> {
    let clipboard = window(app, CLIPBOARD)?;
    let store = state(app);
    store.clipboard_editing.store(false, Ordering::Release);
    clipboard.set_focusable(false).map_err(|error| error.to_string())?;
    apply_position(app, worker, &clipboard).await;
    // Keep tao's internal visibility state in sync: tao's hide() short-circuits
    // when its own VISIBLE flag already equals the requested value, so showing
    // via a raw Win32 call would make window.hide() a no-op. tao itself uses
    // SW_SHOWNOACTIVATE when the window is focusable=false, so this does not
    // activate the panel or force an IME layout switch.
    clipboard.show().map_err(|error| error.to_string())?;
    clipboard.unminimize().map_err(|error| error.to_string())?;
    store.clipboard_visible.store(true, Ordering::Release);
    if let Err(error) = input::enable_navigation(app) {
        eprintln!("SparkClipboard input: unable to enable navigation hook: {error}");
    }
    if let Err(error) = input::enable_outside_click(app) {
        eprintln!("SparkClipboard input: unable to enable outside-click hook: {error}");
    }
    emit_visibility(app, CLIPBOARD, true);
    let _ = app.emit_to(CLIPBOARD, "clipboard-window-shown", ());
    Ok(())
}

pub async fn toggle_clipboard(app: &AppHandle, worker: &WorkerClient) -> Result<(), String> {
    let clipboard = window(app, CLIPBOARD)?;
    if clipboard.is_visible().unwrap_or(false) {
        hide_clipboard(app, true)
    } else {
        show_clipboard(app, worker).await
    }
}

// ---------------------------------------------------------------------------
// Clipboard panel
// ---------------------------------------------------------------------------

pub fn hide_clipboard(app: &AppHandle, clear_editing_target: bool) -> Result<(), String> {
    if let Ok(clipboard) = window(app, CLIPBOARD) {
        record_position(&clipboard);
    }
    input::disable_navigation();
    input::disable_outside_click();
    // A still-visible tray menu keeps the outside-click hook alive.
    if state(app).tray_menu_visible.load(Ordering::Relaxed) {
        input::enable_outside_click(app)?;
    }
    if let Ok(clipboard) = window(app, CLIPBOARD) {
        clipboard.hide().map_err(|error| error.to_string())?;
    }
    let store = state(app);
    store.clipboard_visible.store(false, Ordering::Release);
    store.clipboard_editing.store(false, Ordering::Release);
    if clear_editing_target {
        clear_editing_previous_window(app);
    }
    // Parent-child rule: hiding the clipboard always hides its context menu.
    hide_context_menu_window(app)?;
    emit_visibility(app, CLIPBOARD, false);
    let _ = app.emit_to(CLIPBOARD, "clipboard-window-hidden", ());
    Ok(())
}

pub fn begin_editing(app: &AppHandle) -> Result<(), String> {
    let clipboard = window(app, CLIPBOARD)?;
    #[cfg(windows)]
    {
        capture_editing_previous_window(app, &clipboard)?;
        input::disable_navigation();
        input::disable_outside_click();
    }
    clipboard.set_focusable(true).map_err(|error| error.to_string())?;
    clipboard.set_focus().map_err(|error| error.to_string())?;
    state(app).clipboard_editing.store(true, Ordering::Release);
    Ok(())
}

pub fn end_editing(app: &AppHandle, require_restore: bool) -> Result<(), String> {
    let clipboard = window(app, CLIPBOARD)?;
    #[cfg(windows)]
    let clipboard_hwnd = HWND(clipboard.hwnd().map_err(|error| error.to_string())?.0);
    let store = state(app);
    let was_editing = store.clipboard_editing.swap(false, Ordering::AcqRel);
    let was_focused = was_editing && clipboard.is_focused().unwrap_or(false);
    clipboard.set_focusable(false).map_err(|error| error.to_string())?;
    #[cfg(windows)]
    {
        if clipboard.is_visible().unwrap_or(false) {
            input::enable_navigation(app)?;
            input::enable_outside_click(app)?;
        }
        let previous = take_editing_previous_window(app);
        if was_focused {
            let Some(value) = previous else {
                if require_restore {
                    return Err("The previous input window is unavailable.".to_string());
                }
                return Ok(());
            };
            let previous_hwnd = HWND(value as *mut _);
            if previous_hwnd == clipboard_hwnd
                || !unsafe { IsWindow(Some(previous_hwnd)).as_bool() }
                || !unsafe { SetForegroundWindow(previous_hwnd).as_bool() }
            {
                if require_restore {
                    return Err("The previous input window is unavailable.".to_string());
                }
            }
        }
    }
    Ok(())
}

#[cfg(windows)]
fn capture_editing_previous_window(app: &AppHandle, clipboard: &WebviewWindow) -> Result<(), String> {
    let clipboard_hwnd = HWND(clipboard.hwnd().map_err(|error| error.to_string())?.0);
    let foreground = unsafe { GetForegroundWindow() };
    let store = state(app);
    let mut target = store
        .editing_previous_window
        .lock()
        .map_err(|_| "Clipboard editing focus state is unavailable.".to_string())?;
    *target = (!foreground.0.is_null() && foreground != clipboard_hwnd).then_some(foreground.0 as isize);
    Ok(())
}

fn take_editing_previous_window(app: &AppHandle) -> Option<isize> {
    state(app)
        .editing_previous_window
        .lock()
        .ok()
        .and_then(|mut target| target.take())
}

fn clear_editing_previous_window(app: &AppHandle) {
    if let Ok(mut target) = state(app).editing_previous_window.lock() {
        *target = None;
    }
}

async fn apply_position(app: &AppHandle, worker: &WorkerClient, clipboard: &WebviewWindow) {
    let preferences = match worker
        .call("get_clipboard_presentation_preferences", json!({}))
        .await
    {
        Ok(preferences) => preferences,
        Err(error) => {
            eprintln!("SparkClipboard presentation: preferences unavailable ({}); using pointer anchor.", error.code);
            return;
        }
    };
    let position_mode = preferences
        .get("positionMode")
        .and_then(serde_json::Value::as_str)
        .unwrap_or("caret");
    let anchor = anchor_for(app, position_mode, preferences.get("lastClosedPlacement"))
        .or_else(anchors::primary_work_area_center);
    let Some(anchor) = anchor else {
        return;
    };
    let Some(work_area) = anchors::work_area_for(anchor) else {
        return;
    };
    let Some(size) = clipboard.outer_size().ok() else {
        return;
    };
    let resolved = placement::resolve(
        anchor,
        placement::Size { width: size.width as i32, height: size.height as i32 },
        work_area,
        placement::DEFAULT_GAP,
    );
    if let Err(error) = clipboard.set_position(PhysicalPosition::new(resolved.x, resolved.y)) {
        eprintln!("SparkClipboard presentation: unable to position clipboard panel: {error}");
    }
}

/// Default anchor chain: caret -> pointer -> restored -> primary center.
fn anchor_for(
    app: &AppHandle,
    position_mode: &str,
    last_closed: Option<&serde_json::Value>,
) -> Option<placement::Point> {
    match position_mode {
        "caret" => anchors::caret_anchor(app)
            .or_else(anchors::pointer_anchor)
            .or_else(|| resolve_restored_anchor(last_closed)),
        "restored" => resolve_restored_anchor(last_closed).or_else(anchors::pointer_anchor),
        _ => anchors::pointer_anchor(),
    }
}

fn resolve_restored_anchor(last_closed: Option<&serde_json::Value>) -> Option<placement::Point> {
    let saved: last_position::LastClosedPlacement = last_position::parse(last_closed?)?;
    let candidate = placement::Point { x: saved.x, y: saved.y };
    let current_monitor = anchors::monitor_name_for_point(candidate)?;
    if current_monitor != saved.monitor_id {
        return None;
    }
    Some(candidate)
}

fn record_position(clipboard: &WebviewWindow) {
    let (Ok(position), Ok(size)) = (clipboard.outer_position(), clipboard.outer_size()) else {
        return;
    };
    let Some(monitor) = clipboard.current_monitor().ok().flatten() else {
        return;
    };
    let dpi = (clipboard.scale_factor().unwrap_or(1.0) * 96.0).round() as u32;
    let app = clipboard.app_handle().clone();
    let worker = app.state::<WorkerClient>().inner().clone();
    tauri::async_runtime::spawn(async move {
        let _ = worker
            .call(
                "set_clipboard_last_closed_placement",
                json!({
                    "monitorId": monitor.name(),
                    "x": position.x,
                    "y": position.y,
                    "width": size.width,
                    "height": size.height,
                    "dpi": dpi
                }),
            )
            .await;
    });
}

// ---------------------------------------------------------------------------
// Tray menu
// ---------------------------------------------------------------------------

pub fn prepare_tray_menu(app: &AppHandle, x: f64, y: f64) -> Result<(), String> {
    mark_tray_interaction();
    hide_tray_menu_window(app)?;
    let tray_menu = window(app, TRAY_MENU)?;
    let _ = tray_menu.hide();
    if let Ok(mut anchors) = app.state::<crate::PopupMenuAnchorState>().0.lock() {
        anchors.tray_menu = Some(crate::PopupMenuAnchor { x, y });
    }
    let _ = app.emit_to(TRAY_MENU, "tray-menu-requested", ());
    Ok(())
}

/// Called by the popup layout command after the tray window is positioned and
/// shown by the frontend.
pub fn mark_tray_menu_shown(app: &AppHandle) -> Result<(), String> {
    state(app).tray_menu_visible.store(true, Ordering::Release);
    input::enable_outside_click(app)?;
    emit_visibility(app, TRAY_MENU, true);
    Ok(())
}

fn show_tray_menu_window(app: &AppHandle) -> Result<(), String> {
    let tray_menu = window(app, TRAY_MENU)?;
    tray_menu.show().map_err(|error| error.to_string())?;
    mark_tray_menu_shown(app)
}

pub fn hide_tray_menu_window(app: &AppHandle) -> Result<(), String> {
    let store = state(app);
    let was_visible = store.tray_menu_visible.swap(false, Ordering::AcqRel);
    if was_visible {
        input::disable_outside_click();
        if store.clipboard_visible.load(Ordering::Relaxed) {
            input::enable_outside_click(app)?;
        }
    }
    if let Ok(tray_menu) = window(app, TRAY_MENU) {
        tray_menu.hide().map_err(|error| error.to_string())?;
    }
    emit_visibility(app, TRAY_MENU, false);
    Ok(())
}

// ---------------------------------------------------------------------------
// Clipboard context menu (child of the clipboard panel)
// ---------------------------------------------------------------------------

fn show_context_menu_window(app: &AppHandle) -> Result<(), String> {
    let context_menu = window(app, CONTEXT_MENU)?;
    context_menu.show().map_err(|error| error.to_string())?;
    state(app).context_menu_visible.store(true, Ordering::Release);
    emit_visibility(app, CONTEXT_MENU, true);
    Ok(())
}

/// Called by the popup layout command after the context menu is positioned and
/// shown by the frontend.
pub fn mark_context_menu_shown(app: &AppHandle) -> Result<(), String> {
    state(app).context_menu_visible.store(true, Ordering::Release);
    emit_visibility(app, CONTEXT_MENU, true);
    Ok(())
}

pub fn hide_context_menu_window(app: &AppHandle) -> Result<(), String> {
    if let Ok(context_menu) = window(app, CONTEXT_MENU) {
        context_menu.hide().map_err(|error| error.to_string())?;
    }
    state(app).context_menu_visible.store(false, Ordering::Release);
    let _ = app.emit_to(CLIPBOARD, "clipboard-context-menu-closed", ());
    emit_visibility(app, CONTEXT_MENU, false);
    Ok(())
}

// ---------------------------------------------------------------------------
// Main window
// ---------------------------------------------------------------------------

fn show_main(app: &AppHandle) -> Result<(), String> {
    let main_window = window(app, MAIN)?;
    main_window.show().map_err(|error| error.to_string())?;
    main_window.set_focus().map_err(|error| error.to_string())
}

fn hide_main(app: &AppHandle) -> Result<(), String> {
    let main_window = window(app, MAIN)?;
    main_window.hide().map_err(|error| error.to_string())
}

// ---------------------------------------------------------------------------
// Outside-click dismissal (priority ordered)
// ---------------------------------------------------------------------------

pub fn handle_outside_click(app: &AppHandle, x: i32, y: i32) {
    if recently_tray_interacted() {
        return;
    }
    let store = state(app);

    // 1. A visible context menu owns this click: close only the menu.
    if store.context_menu_visible.load(Ordering::Relaxed) {
        if !point_in_window(app, CONTEXT_MENU, x, y) {
            let _ = hide_context_menu_window(app);
        }
        return;
    }

    // 2. A visible tray menu owns this click: close only the tray menu.
    if store.tray_menu_visible.load(Ordering::Relaxed) {
        if !point_in_window(app, TRAY_MENU, x, y) {
            let _ = hide_tray_menu_window(app);
        }
        return;
    }

    // 3. Otherwise close the clipboard panel when clicked outside (unless
    //    pinned). Hiding the clipboard cascades to its context menu.
    if store.should_auto_hide_clipboard() && !point_in_window(app, CLIPBOARD, x, y) {
        let _ = hide_clipboard(app, true);
    }
}
