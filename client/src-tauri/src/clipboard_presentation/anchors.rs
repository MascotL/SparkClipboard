//! Windows anchor acquisition: pointer, caret and monitor work areas.
//!
//! Caret lookup follows the Ditto-style best-effort contract: the API is
//! queried, coordinates are translated to screen space, SparkClipboard's own
//! windows are rejected, and every failure is a None that callers must treat
//! as "fall back to the pointer", never as a blocked show.

#[cfg(windows)]
use tauri::{AppHandle, Manager};
use windows::Win32::Foundation::{HWND, POINT, RECT};
#[cfg(windows)]
use windows::Win32::Graphics::Gdi::{ClientToScreen, GetMonitorInfoW, MonitorFromPoint, MONITORINFO, MONITORINFOEXW, MONITOR_DEFAULTTONEAREST, MONITOR_DEFAULTTOPRIMARY};
#[cfg(windows)]
use windows::Win32::UI::WindowsAndMessaging::{GetCursorPos, GetGUIThreadInfo, GUITHREADINFO};

use super::placement::{Point, WorkArea};

pub fn pointer_anchor() -> Option<Point> {
    let mut point = POINT::default();
    if unsafe { GetCursorPos(&mut point) }.is_err() {
        return None;
    }
    Some(Point { x: point.x, y: point.y })
}

#[cfg(windows)]
pub fn caret_anchor(app: &AppHandle) -> Option<Point> {
    let mut info = GUITHREADINFO::default();
    info.cbSize = std::mem::size_of::<GUITHREADINFO>() as u32;
    if unsafe { GetGUIThreadInfo(0, &mut info) }.is_err() {
        return None;
    }
    let rect = info.rcCaret;
    if info.hwndCaret.0.is_null() || (rect.left == 0 && rect.top == 0 && rect.right == 0 && rect.bottom == 0) {
        return None;
    }
    let is_self = ["clipboard", "clipboard-context-menu"].into_iter().any(|label| {
        app.get_webview_window(label)
            .and_then(|window| window.hwnd().ok())
            .map(|hwnd| HWND(hwnd.0) == info.hwndCaret)
            .unwrap_or(false)
    });
    if is_self {
        return None;
    }
    let mut point = POINT { x: rect.left, y: rect.top };
    if !unsafe { ClientToScreen(info.hwndCaret, &mut point) }.as_bool() {
        return None;
    }
    Some(Point { x: point.x, y: point.y })
}

pub fn work_area_for(point: Point) -> Option<WorkArea> {
    let monitor = unsafe { MonitorFromPoint(POINT { x: point.x, y: point.y }, MONITOR_DEFAULTTONEAREST) };
    let mut info = MONITORINFO::default();
    info.cbSize = std::mem::size_of::<MONITORINFO>() as u32;
    if !unsafe { GetMonitorInfoW(monitor, &mut info) }.as_bool() {
        return None;
    }
    Some(work_area_from_rect(&info.rcWork))
}

pub fn primary_work_area_center() -> Option<Point> {
    let monitor = unsafe { MonitorFromPoint(POINT { x: 0, y: 0 }, MONITOR_DEFAULTTOPRIMARY) };
    let mut info = MONITORINFO::default();
    info.cbSize = std::mem::size_of::<MONITORINFO>() as u32;
    if !unsafe { GetMonitorInfoW(monitor, &mut info) }.as_bool() {
        return None;
    }
    Some(Point {
        x: info.rcWork.left.saturating_add(info.rcWork.right).saturating_div(2),
        y: info.rcWork.top.saturating_add(info.rcWork.bottom).saturating_div(2),
    })
}

#[cfg(windows)]
pub fn monitor_name_for_point(point: Point) -> Option<String> {
    let monitor = unsafe { MonitorFromPoint(POINT { x: point.x, y: point.y }, MONITOR_DEFAULTTONEAREST) };
    let mut info = MONITORINFOEXW::default();
    info.monitorInfo.cbSize = std::mem::size_of::<MONITORINFOEXW>() as u32;
    if !unsafe { GetMonitorInfoW(monitor, &mut info.monitorInfo) }.as_bool() {
        return None;
    }
    let bytes = info.szDevice;
    let end = bytes.iter().position(|byte| *byte == 0).unwrap_or(bytes.len());
    Some(String::from_utf16_lossy(&bytes[..end]))
}

fn work_area_from_rect(rect: &RECT) -> WorkArea {
    WorkArea {
        left: rect.left,
        top: rect.top,
        right: rect.right,
        bottom: rect.bottom,
    }
}
