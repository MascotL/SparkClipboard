use std::sync::Mutex;
use std::sync::atomic::Ordering;

use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
mod worker_protocol;
mod worker_client;
mod input;
mod clipboard_presentation;
mod window_manager;
use worker_client::{WorkerClient, WorkerCommandError};
#[cfg(windows)]
mod visual_resize_guard;

use tauri::{tray::{MouseButton, MouseButtonState, TrayIconBuilder, TrayIconEvent}, Emitter, Manager, PhysicalPosition, PhysicalSize, WebviewUrl, WebviewWindow, WebviewWindowBuilder};
#[cfg(windows)]
use windows::Win32::Foundation::HWND;
#[cfg(windows)]
use windows::Win32::UI::Input::KeyboardAndMouse::{SendInput, INPUT, INPUT_0, INPUT_KEYBOARD, KEYBDINPUT, KEYEVENTF_KEYUP, VK_CONTROL};
#[cfg(windows)]
use windows::Win32::UI::WindowsAndMessaging::{GetForegroundWindow, IsWindow};

struct PasteOperationGate(tokio::sync::Mutex<()>);

#[derive(Clone, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
struct ClipboardContextTarget {
    source: String,
    panel_type: String,
    item_id: String,
    pinned: bool,
    favorite: bool,
    capabilities: ClipboardContextCapabilities,
}

#[derive(Clone, Deserialize, Serialize, Default)]
#[serde(rename_all = "camelCase")]
struct ClipboardContextCapabilities {
    can_paste: bool,
    can_copy_as_plain_text: bool,
    can_reveal_original: bool,
    has_recovery_copy: bool,
    can_open_link: bool,
    can_search_web: bool,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct ClipboardContextMenuRequest {
    x: f64,
    y: f64,
    target: ClipboardContextTarget,
}

struct ClipboardContextMenuState(Mutex<Option<ClipboardContextTarget>>);

#[derive(Clone, Copy)]
pub(crate) struct PopupMenuAnchor {
    pub(crate) x: f64,
    pub(crate) y: f64,
}

#[derive(Default)]
struct PopupMenuAnchors {
    pub(crate) clipboard_context_menu: Option<PopupMenuAnchor>,
    pub(crate) tray_menu: Option<PopupMenuAnchor>,
}

pub(crate) struct PopupMenuAnchorState(pub(crate) Mutex<PopupMenuAnchors>);

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct PopupMenuLayoutRequest {
    menu: String,
    content_width: f64,
    content_height: f64,
    scale_factor: f64,
}

const POPUP_SHADOW_INSET: i32 = 10;

#[derive(Clone, Serialize)]
#[serde(rename_all = "camelCase")]
struct ClipboardContextAction {
    command: String,
    target: ClipboardContextTarget,
}

#[tauri::command]
fn show_main(app: tauri::AppHandle) -> Result<(), String> {
    window_manager::show(&app, window_manager::MAIN)
}

#[tauri::command]
async fn show_clipboard(app: tauri::AppHandle, worker: tauri::State<'_, WorkerClient>) -> Result<(), String> {
    window_manager::show_clipboard(&app, &worker).await
}

#[tauri::command]
fn hide_window(window: WebviewWindow) -> Result<(), String> {
    let result = window_manager::hide(window.app_handle(), window.label());
    if let Err(ref error) = result {
        eprintln!("SparkClipboard window: hide '{}' failed: {error}", window.label());
    }
    result
}

#[tauri::command]
fn begin_clipboard_editing(
    app: tauri::AppHandle,
) -> Result<(), String> {
    window_manager::controller::begin_editing(&app)
}

#[tauri::command]
fn end_clipboard_editing(
    app: tauri::AppHandle,
) -> Result<(), String> {
    window_manager::controller::end_editing(&app, false)
}

#[tauri::command]
fn exit_app(app: tauri::AppHandle) {
    app.exit(0);
}

#[tauri::command]
fn restart_app(app: tauri::AppHandle) {
    #[cfg(debug_assertions)]
    {
        // `tauri dev` serves all pages from Vite's localhost. Restarting this child
        // process can orphan that server and leave WebView2 on its native error page.
        let _ = app.get_webview_window("tray-menu").map(|window| window.hide());
        let _ = app.emit("app-soft-restart", ());
    }

    #[cfg(not(debug_assertions))]
    app.restart();
}

#[tauri::command]
fn set_clipboard_hide_on_focus_loss(enabled: bool, app: tauri::AppHandle) {
    // "Hide on focus loss" is the inverse of the pinned flag: when the user
    // pins the panel, outside clicks must not dismiss it.
    app.state::<window_manager::WindowStateStore>()
        .clipboard_pinned
        .store(!enabled, Ordering::Relaxed);
}

#[tauri::command]
async fn get_navigation_bindings(worker: tauri::State<'_, WorkerClient>) -> Result<Value, WorkerCommandError> {
    match worker.call("get_navigation_bindings", json!({})).await {
        Ok(bindings) => {
            #[cfg(windows)]
            {
                let parsed = input::bindings::parse_panel_navigation_value(&bindings)
                    .map_err(|message| WorkerCommandError { code: "COMMUNICATION_PROTOCOL_ERROR".into(), message })?;
                input::panel_navigation::apply_bindings(parsed)
                    .map_err(|message| WorkerCommandError { code: "COMMUNICATION_PROTOCOL_ERROR".into(), message })?;
            }
            Ok(bindings)
        }
        Err(error) => Err(error),
    }
}

#[tauri::command]
async fn get_input_bindings(app: tauri::AppHandle, worker: tauri::State<'_, WorkerClient>) -> Result<Value, WorkerCommandError> {
    match worker.call("get_input_bindings", json!({})).await {
        Ok(bindings) => {
            #[cfg(windows)]
            input::apply_input_bindings(&app, &bindings)
                .map_err(|message| WorkerCommandError { code: "COMMUNICATION_PROTOCOL_ERROR".into(), message })?;
            Ok(bindings)
        }
        Err(error) => Err(error),
    }
}

#[tauri::command]
async fn get_clipboard_presentation_preferences(
    worker: tauri::State<'_, WorkerClient>,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "get_clipboard_presentation_preferences", json!({})).await
}

#[tauri::command]
async fn set_clipboard_presentation_position_mode(
    worker: tauri::State<'_, WorkerClient>,
    position_mode: String,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "set_clipboard_presentation_position_mode", json!({ "positionMode": position_mode })).await
}

async fn invoke_worker(
    worker: tauri::State<'_, WorkerClient>,
    method: &str,
    params: Value,
) -> Result<Value, WorkerCommandError> {
    worker.call(method, params).await
}

#[tauri::command]
async fn list_clipboard_history(
    worker: tauri::State<'_, WorkerClient>,
    request: Option<Value>,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "list_clipboard_history", request.unwrap_or_else(|| json!({}))).await
}

#[tauri::command]
async fn list_clipboard_favorites(
    worker: tauri::State<'_, WorkerClient>,
    request: Option<Value>,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "list_clipboard_favorites", request.unwrap_or_else(|| json!({}))).await
}

#[tauri::command]
async fn get_appearance_text_font(
    worker: tauri::State<'_, WorkerClient>,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "get_appearance_text_font", json!({})).await
}

#[tauri::command]
async fn set_appearance_text_font(
    worker: tauri::State<'_, WorkerClient>,
    font_family: String,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "set_appearance_text_font", json!({ "fontFamily": font_family })).await
}

#[tauri::command]
async fn reset_appearance_text_font(
    worker: tauri::State<'_, WorkerClient>,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "reset_appearance_text_font", json!({})).await
}

#[tauri::command]
async fn get_clip_item(
    worker: tauri::State<'_, WorkerClient>,
    id: String,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "get_clip_item", json!({ "id": id })).await
}

#[tauri::command]
async fn set_clip_favorite(
    worker: tauri::State<'_, WorkerClient>,
    id: String,
    value: bool,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "set_clip_favorite", json!({ "id": id, "value": value })).await
}

#[tauri::command]
async fn set_clip_pinned(
    worker: tauri::State<'_, WorkerClient>,
    id: String,
    value: bool,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "set_clip_pinned", json!({ "id": id, "value": value })).await
}

#[tauri::command]
async fn read_clipboard_resource(
    worker: tauri::State<'_, WorkerClient>,
    key: String,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "read_resource", json!({ "key": key })).await
}

#[tauri::command]
async fn get_clip_file_entry_icon(
    worker: tauri::State<'_, WorkerClient>,
    clip_id: String,
    entry_id: String,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "get_clip_file_entry_icon", json!({ "clipId": clip_id, "entryId": entry_id })).await
}

#[tauri::command]
async fn delete_clip(
    worker: tauri::State<'_, WorkerClient>,
    id: String,
) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "delete_clip", json!({ "id": id })).await
}

#[tauri::command]
async fn paste_clip(
    app: tauri::AppHandle,
    worker: tauri::State<'_, WorkerClient>,
    gate: tauri::State<'_, PasteOperationGate>,
    id: String,
) -> Result<Value, WorkerCommandError> {
    paste_history_item(&app, &worker, &gate, id).await
}

/// Semantic v1 entry point. The legacy `paste_clip` command remains only for
/// one release so older frontends do not silently lose their action.
#[tauri::command]
async fn paste_clip_to_previous_focus(
    app: tauri::AppHandle,
    worker: tauri::State<'_, WorkerClient>,
    gate: tauri::State<'_, PasteOperationGate>,
    id: String,
) -> Result<Value, WorkerCommandError> {
    paste_history_item(&app, &worker, &gate, id).await
}

async fn paste_history_item(
    app: &tauri::AppHandle,
    worker: &WorkerClient,
    gate: &PasteOperationGate,
    id: String,
) -> Result<Value, WorkerCommandError> {
    let _operation = gate.0.try_lock().map_err(|_| WorkerCommandError {
        code: "PASTE_IN_PROGRESS".into(),
        message: "A clipboard paste operation is already in progress.".into(),
    })?;
    eprintln!("SparkClipboard paste: restoring clip {id}.");
    let restored = worker.call("paste_clip", json!({ "id": id })).await.map_err(|error| {
        eprintln!("SparkClipboard paste: clipboard restore failed for clip {id}: {}.", error.code);
        error
    })?;
    eprintln!("SparkClipboard paste: clipboard restore completed for clip {id}.");

    finish_paste_to_foreground(app).await?;
    eprintln!("SparkClipboard paste: Ctrl+V injection completed for clip {id}.");
    Ok(restored)
}

/// Puts an arbitrary short string (e.g. an emoji) on the clipboard and pastes
/// it into the live foreground window, following the same focus-preserving
/// transaction as item paste.
#[tauri::command]
async fn paste_text_to_previous_focus(
    app: tauri::AppHandle,
    worker: tauri::State<'_, WorkerClient>,
    gate: tauri::State<'_, PasteOperationGate>,
    text: String,
) -> Result<Value, WorkerCommandError> {
    let _operation = gate.0.try_lock().map_err(|_| WorkerCommandError {
        code: "PASTE_IN_PROGRESS".into(),
        message: "A clipboard paste operation is already in progress.".into(),
    })?;
    eprintln!("SparkClipboard paste: writing plain text to the system clipboard.");
    let written = worker
        .call("write_plain_text", json!({ "text": text }))
        .await
        .map_err(|error| {
            eprintln!("SparkClipboard paste: plain-text write failed: {}.", error.code);
            error
        })?;
    finish_paste_to_foreground(&app).await?;
    eprintln!("SparkClipboard paste: plain-text Ctrl+V injection completed.");
    Ok(written)
}

/// Shared tail of every focus-preserving paste: end editing, hide the panel,
/// validate the live foreground target, then inject Ctrl+V.
async fn finish_paste_to_foreground(app: &tauri::AppHandle) -> Result<(), WorkerCommandError> {
    // Editing is the sole exception to non-activating browsing. Return the
    // user to its saved input window before asking Windows for the live target.
    window_manager::controller::end_editing(app, true).map_err(|_| WorkerCommandError {
        code: "FOCUS_TARGET_UNAVAILABLE".into(),
        message: "The previous input window is no longer available.".into(),
    })?;

    // A pinned panel stays visible. In both modes it remains non-activating;
    // target selection below is deliberately based on the live foreground HWND.
    if app.state::<window_manager::WindowStateStore>().should_auto_hide_clipboard() {
        let _ = window_manager::hide(app, window_manager::CLIPBOARD);
    }
    let _ = window_manager::hide(app, window_manager::CONTEXT_MENU);
    tokio::time::sleep(std::time::Duration::from_millis(50)).await;
    #[cfg(windows)]
    {
        let target = live_paste_target(app)?;
        validate_paste_target(app, target).map_err(|error| {
            eprintln!("SparkClipboard paste: live target validation failed: {}.", error.code);
            error
        })?;
        send_paste_shortcut().map_err(|error| {
            eprintln!("SparkClipboard paste: Ctrl+V injection failed: {}.", error.code);
            error
        })?;
    }
    #[cfg(not(windows))]
    {
        return Err(WorkerCommandError { code: "FOCUS_TARGET_UNAVAILABLE".into(), message: "Focus-preserving paste is available only on Windows.".into() });
    }
    Ok(())
}

#[cfg(windows)]
fn live_paste_target(app: &tauri::AppHandle) -> Result<HWND, WorkerCommandError> {
    let target = unsafe { GetForegroundWindow() };
    if target.0.is_null() {
        return Err(WorkerCommandError { code: "FOCUS_TARGET_UNAVAILABLE".into(), message: "No foreground input window is available.".into() });
    }
    validate_paste_target(app, target)?;
    Ok(target)
}

#[cfg(windows)]
fn validate_paste_target(app: &tauri::AppHandle, target: HWND) -> Result<(), WorkerCommandError> {
    let is_clipboard_window = app.get_webview_window("clipboard")
        .and_then(|window| window.hwnd().ok())
        .map(|hwnd| HWND(hwnd.0) == target)
        .unwrap_or(false);
    let is_context_menu = app.get_webview_window("clipboard-context-menu")
        .and_then(|window| window.hwnd().ok())
        .map(|hwnd| HWND(hwnd.0) == target)
        .unwrap_or(false);
    if is_clipboard_window || is_context_menu {
        eprintln!("SparkClipboard paste: live target points at a SparkClipboard window.");
        return Err(WorkerCommandError { code: "FOCUS_TARGET_UNAVAILABLE".into(), message: "The original input window is no longer available.".into() });
    }
    if !unsafe { IsWindow(Some(target)).as_bool() } {
        eprintln!("SparkClipboard paste: live target window was destroyed.");
        return Err(WorkerCommandError { code: "FOCUS_TARGET_UNAVAILABLE".into(), message: "The original input window is no longer available.".into() });
    }
    if unsafe { GetForegroundWindow() } != target {
        eprintln!("SparkClipboard paste: foreground changed before Ctrl+V injection.");
        return Err(WorkerCommandError { code: "FOCUS_TARGET_UNAVAILABLE".into(), message: "The original input window is no longer available.".into() });
    }
    Ok(())
}

#[cfg(windows)]
fn send_paste_shortcut() -> Result<(), WorkerCommandError> {
    let mut inputs = [INPUT::default(); 4];
    for input in &mut inputs { input.r#type = INPUT_KEYBOARD; }
    unsafe {
        inputs[0].Anonymous = INPUT_0 { ki: KEYBDINPUT { wVk: VK_CONTROL, ..Default::default() } };
        inputs[1].Anonymous = INPUT_0 { ki: KEYBDINPUT { wVk: windows::Win32::UI::Input::KeyboardAndMouse::VIRTUAL_KEY(0x56), ..Default::default() } };
        inputs[2].Anonymous = INPUT_0 { ki: KEYBDINPUT { wVk: windows::Win32::UI::Input::KeyboardAndMouse::VIRTUAL_KEY(0x56), dwFlags: KEYEVENTF_KEYUP, ..Default::default() } };
        inputs[3].Anonymous = INPUT_0 { ki: KEYBDINPUT { wVk: VK_CONTROL, dwFlags: KEYEVENTF_KEYUP, ..Default::default() } };
        if SendInput(&inputs, std::mem::size_of::<INPUT>() as i32) != inputs.len() as u32 {
            return Err(WorkerCommandError { code: "INPUT_INJECTION_BLOCKED".into(), message: "Windows did not accept the paste shortcut.".into() });
        }
    }
    Ok(())
}

#[tauri::command]
async fn copy_clip_as_plain_text(worker: tauri::State<'_, WorkerClient>, id: String) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "copy_clip_as_plain_text", json!({ "id": id })).await
}

#[tauri::command]
async fn open_clip_link(worker: tauri::State<'_, WorkerClient>, id: String) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "open_clip_link", json!({ "id": id })).await
}

#[tauri::command]
async fn search_clip_web(worker: tauri::State<'_, WorkerClient>, id: String) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "search_clip_web", json!({ "id": id })).await
}

#[tauri::command]
async fn reveal_clip_original(worker: tauri::State<'_, WorkerClient>, id: String) -> Result<Value, WorkerCommandError> {
    invoke_worker(worker, "reveal_clip_original", json!({ "id": id })).await
}

#[tauri::command]
fn show_clipboard_context_menu(
    app: tauri::AppHandle,
    request: ClipboardContextMenuRequest,
    state: tauri::State<'_, ClipboardContextMenuState>,
    anchors: tauri::State<'_, PopupMenuAnchorState>,
) -> Result<(), String> {
    let target = request.target;
    *state.0.lock().map_err(|_| "Clipboard context menu state is unavailable.".to_string())? = Some(target.clone());

    window_manager::hide(&app, window_manager::CONTEXT_MENU)?;
    anchors.0.lock().map_err(|_| "Popup menu anchor state is unavailable.".to_string())?
        .clipboard_context_menu = Some(PopupMenuAnchor { x: request.x, y: request.y });
    app.emit_to("clipboard-context-menu", "clipboard-context-menu-target", target)
        .map_err(|error| error.to_string())
}

#[tauri::command]
fn get_clipboard_context_target(
    state: tauri::State<'_, ClipboardContextMenuState>,
) -> Result<Option<ClipboardContextTarget>, String> {
    state.0.lock()
        .map(|target| target.clone())
        .map_err(|_| "Clipboard context menu state is unavailable.".to_string())
}

#[tauri::command]
fn get_popup_menu_pending(
    menu: String,
    anchors: tauri::State<'_, PopupMenuAnchorState>,
) -> Result<bool, String> {
    let anchors = anchors.0.lock().map_err(|_| "Popup menu anchor state is unavailable.".to_string())?;
    match menu.as_str() {
        "clipboard-context-menu" => Ok(anchors.clipboard_context_menu.is_some()),
        "tray-menu" => Ok(anchors.tray_menu.is_some()),
        _ => Err("Unknown popup menu.".to_string()),
    }
}

fn get_popup_anchor(menu: &str, anchors: &PopupMenuAnchors) -> Result<PopupMenuAnchor, String> {
    match menu {
        "clipboard-context-menu" => anchors.clipboard_context_menu,
        "tray-menu" => anchors.tray_menu,
        _ => return Err("Unknown popup menu.".to_string()),
    }.ok_or_else(|| "Popup menu is not pending.".to_string())
}

fn place_popup_menu(menu: &str, window: &WebviewWindow, anchor: PopupMenuAnchor, width: u32, height: u32) -> Result<(), String> {
    let monitor = window.monitor_from_point(anchor.x, anchor.y)
        .map_err(|error| error.to_string())?
        .or_else(|| window.primary_monitor().ok().flatten());

    let size = PhysicalSize::new(width, height);
    window.set_size(size).map_err(|error| error.to_string())?;

    let position = if let Some(monitor) = monitor {
        let work_area = monitor.work_area();
        let left = work_area.position.x;
        let top = work_area.position.y;
        let right = left + work_area.size.width as i32;
        let bottom = top + work_area.size.height as i32;
        let width = width as i32;
        let height = height as i32;
        let inset = POPUP_SHADOW_INSET;
        let right_down = PhysicalPosition::new(anchor.x.round() as i32 - inset, anchor.y.round() as i32 - inset);
        let left_down = PhysicalPosition::new(anchor.x.round() as i32 - width + inset, anchor.y.round() as i32 - inset);
        let right_up = PhysicalPosition::new(anchor.x.round() as i32 - inset, anchor.y.round() as i32 - height + inset);
        let left_up = PhysicalPosition::new(anchor.x.round() as i32 - width + inset, anchor.y.round() as i32 - height + inset);
        let candidates = match menu {
            // Clipboard context menu follows the requested right/down, left/down, right/up, left/up order.
            "clipboard-context-menu" => [right_down, left_down, right_up, left_up],
            // The notification area normally sits at the lower edge, so preserve its previous upward behavior.
            "tray-menu" => [left_up, right_up, left_down, right_down],
            _ => return Err("Unknown popup menu.".to_string()),
        };

        candidates.into_iter().find(|candidate| {
            candidate.x >= left && candidate.y >= top
                && candidate.x + width <= right && candidate.y + height <= bottom
        }).unwrap_or_else(|| PhysicalPosition::new(
            (anchor.x.round() as i32 - inset).clamp(left, (right - width).max(left)),
            (anchor.y.round() as i32 - inset).clamp(top, (bottom - height).max(top)),
        ))
    } else {
        PhysicalPosition::new(anchor.x.round() as i32 - POPUP_SHADOW_INSET, anchor.y.round() as i32 - POPUP_SHADOW_INSET)
    };

    window.set_position(position).map_err(|error| error.to_string())?;
    Ok(())
}

#[tauri::command]
fn sync_popup_menu_layout(
    app: tauri::AppHandle,
    request: PopupMenuLayoutRequest,
    anchors: tauri::State<'_, PopupMenuAnchorState>,
) -> Result<(), String> {
    let anchor_state = anchors.0.lock()
        .map_err(|_| "Popup menu anchor state is unavailable.".to_string())?;
    let anchor = get_popup_anchor(&request.menu, &anchor_state)?;
    drop(anchor_state);
    let window = app.get_webview_window(&request.menu)
        .ok_or_else(|| "Popup menu window is not configured.".to_string())?;
    let scale_factor = if request.scale_factor.is_finite() && request.scale_factor > 0.0 {
        request.scale_factor
    } else {
        window.scale_factor().map_err(|error| error.to_string())?
    };
    let width = ((request.content_width.max(1.0) + (POPUP_SHADOW_INSET * 2) as f64) * scale_factor).ceil() as u32;
    let height = ((request.content_height.max(1.0) + (POPUP_SHADOW_INSET * 2) as f64) * scale_factor).ceil() as u32;
    let was_visible = window.is_visible().unwrap_or(false);

    place_popup_menu(&request.menu, &window, anchor, width, height)?;
    if !was_visible {
        window.set_focusable(false).map_err(|error| error.to_string())?;
        window.show().map_err(|error| error.to_string())?;
        if request.menu == window_manager::TRAY_MENU {
            window_manager::controller::mark_tray_menu_shown(&app)?;
        } else if request.menu == window_manager::CONTEXT_MENU {
            window_manager::controller::mark_context_menu_shown(&app)?;
        }
    }
    Ok(())
}

#[tauri::command]
fn hide_clipboard_context_menu(app: tauri::AppHandle) -> Result<(), String> {
    window_manager::hide(&app, window_manager::CONTEXT_MENU)
}

#[tauri::command]
async fn run_clipboard_context_action(
    app: tauri::AppHandle,
    command: String,
    state: tauri::State<'_, ClipboardContextMenuState>,
    worker: tauri::State<'_, WorkerClient>,
    gate: tauri::State<'_, PasteOperationGate>,
) -> Result<(), String> {
    let target = state.0.lock()
        .map_err(|_| "Clipboard context menu state is unavailable.".to_string())?
        .clone();

    if let Some(target) = target {
        // 实体动作由 Worker 根据 item_id 重新读取并授权；这里绝不接收文本、路径或 URL。
        let worker_action = match command.as_str() {
            "paste" => None,
            "copy" => Some("copy_clip_as_plain_text"),
            "open-link" => Some("open_clip_link"),
            "search" => Some("search_clip_web"),
            "reveal" => Some("reveal_clip_original"),
            _ => None,
        };
        if command == "paste" {
            let result = paste_history_item(&app, &worker, &gate, target.item_id).await;
            let _ = window_manager::hide(&app, window_manager::CONTEXT_MENU);
            result.map_err(|error| error.message)?;
            return Ok(());
        }
        if let Some(method) = worker_action {
            let result = invoke_worker(worker, method, json!({ "id": target.item_id }));
            // 操作后的菜单应立即收起，即便 Worker 返回不可用错误。
            let _ = window_manager::hide(&app, window_manager::CONTEXT_MENU);
            result.await.map_err(|error| error.message)?;
            return Ok(());
        }
        app.emit_to(
            "clipboard",
            "clipboard-context-menu-action",
            ClipboardContextAction { command, target },
        )
        .map_err(|error| error.to_string())?;
    }

    window_manager::hide(&app, window_manager::CONTEXT_MENU)
}

fn show_tray_menu(app: &tauri::AppHandle, x: f64, y: f64) {
    let _ = window_manager::controller::prepare_tray_menu(app, x, y);
}

pub fn run() {
    tauri::Builder::default()
        .plugin(tauri_plugin_global_shortcut::Builder::new().build())
        .manage(window_manager::WindowStateStore::default())
        .manage(PasteOperationGate(tokio::sync::Mutex::new(())))
        .manage(WorkerClient::default())
        .manage(ClipboardContextMenuState(Mutex::new(None)))
        .manage(PopupMenuAnchorState(Mutex::new(PopupMenuAnchors::default())))
        .invoke_handler(tauri::generate_handler![show_main, show_clipboard, hide_window, exit_app, restart_app, set_clipboard_hide_on_focus_loss, get_navigation_bindings, get_input_bindings, get_clipboard_presentation_preferences, set_clipboard_presentation_position_mode, begin_clipboard_editing, end_clipboard_editing, list_clipboard_history, list_clipboard_favorites, get_appearance_text_font, set_appearance_text_font, reset_appearance_text_font, get_clip_item, set_clip_favorite, set_clip_pinned, read_clipboard_resource, get_clip_file_entry_icon, delete_clip, paste_clip, paste_clip_to_previous_focus, paste_text_to_previous_focus, copy_clip_as_plain_text, open_clip_link, search_clip_web, reveal_clip_original, show_clipboard_context_menu, get_clipboard_context_target, hide_clipboard_context_menu, get_popup_menu_pending, sync_popup_menu_layout, run_clipboard_context_action])
        .setup(|app| {
            input::remember_main_thread();
            app.state::<WorkerClient>().start_event_listener(app.handle().clone());

            #[cfg(windows)]
            {
                let clipboard = app
                    .get_webview_window("clipboard")
                    .ok_or_else(|| "Clipboard window is not configured.".to_string())?;
                WebviewWindowBuilder::new(app, "clipboard-context-menu", WebviewUrl::App("clipboard-context-menu.html".into()))
                    .title("剪切板项目菜单")
                    .inner_size(64.0, 64.0)
                    .decorations(false)
                    .transparent(true)
                    .shadow(false)
                    .visible(false)
                    .resizable(false)
                    .maximizable(false)
                    .minimizable(false)
                    .skip_taskbar(true)
                    .focusable(false)
                    .owner(&clipboard)?
                    .build()?;
            }

            #[cfg(windows)]
            for label in ["main", "clipboard"] {
                let window = app
                    .get_webview_window(label)
                    .ok_or_else(|| format!("Window '{label}' is not configured."))?;
                visual_resize_guard::install(&window)?;
            }

            let mut tray = TrayIconBuilder::with_id("sparkclipboard-tray")
                .tooltip("SparkClipboard")
                .show_menu_on_left_click(false)
                .on_tray_icon_event(|tray, event| match event {
                    TrayIconEvent::Click { button: MouseButton::Right, button_state: MouseButtonState::Up, position, .. } => {
                        show_tray_menu(tray.app_handle(), position.x, position.y);
                    }
                    TrayIconEvent::Click { button: MouseButton::Left, button_state: MouseButtonState::Up, .. } => {
                        let app = tray.app_handle().clone();
                        let worker = app.state::<WorkerClient>().inner().clone();
                        tauri::async_runtime::spawn(async move {
                            let _ = window_manager::show_clipboard(&app, &worker).await;
                        });
                    }
                    TrayIconEvent::DoubleClick { button: MouseButton::Left, .. } => {
                        let app = tray.app_handle().clone();
                        let worker = app.state::<WorkerClient>().inner().clone();
                        tauri::async_runtime::spawn(async move {
                            let _ = window_manager::show_clipboard(&app, &worker).await;
                        });
                    }
                    _ => {}
                });
            if let Some(icon) = app.default_window_icon() {
                tray = tray.icon(icon.clone());
            }
            tray.build(app)?;
            Ok(())
        })
        .on_window_event(|window, event| {
            if let tauri::WindowEvent::CloseRequested { api, .. } = event {
                api.prevent_close();
                if window.label() == "clipboard" {
                    let _ = window_manager::hide(window.app_handle(), window_manager::CLIPBOARD);
                } else {
                    let _ = window.hide();
                }
                return;
            }

            if window.label() == "clipboard" && matches!(event, tauri::WindowEvent::Focused(false))
                && window.app_handle().state::<window_manager::WindowStateStore>().clipboard_editing.load(Ordering::Acquire)
                && !window.app_handle().state::<window_manager::WindowStateStore>().clipboard_pinned.load(Ordering::Relaxed)
            {
                let _ = window_manager::hide(window.app_handle(), window_manager::CLIPBOARD);
                return;
            }

            let should_hide = match window.label() {
                "tray-menu" => matches!(event, tauri::WindowEvent::Focused(false)),
                _ => false,
            };

            if should_hide {
                let _ = window_manager::hide(window.app_handle(), window_manager::TRAY_MENU);
            }
        })
        .run(tauri::generate_context!())
        .expect("error while running SparkClipboard");
}
