//! Central window lifecycle management.
//!
//! All four windows (main, clipboard, tray-menu, clipboard-context-menu) are
//! shown/hidden/toggled through this module. State lives in one store, events
//! are emitted from one place, and outside clicks are dismissed by priority.

pub mod controller;
pub mod labels;
pub mod state;

pub use labels::{CLIPBOARD, CONTEXT_MENU, MAIN, TRAY_MENU};
pub use state::WindowStateStore;

use tauri::AppHandle;

use crate::worker_client::WorkerClient;

pub fn show(app: &AppHandle, label: &str) -> Result<(), String> {
    controller::show(app, label)
}

pub fn hide(app: &AppHandle, label: &str) -> Result<(), String> {
    controller::hide(app, label)
}

pub async fn show_clipboard(app: &AppHandle, worker: &WorkerClient) -> Result<(), String> {
    controller::show_clipboard(app, worker).await
}

pub async fn toggle_clipboard(app: &AppHandle, worker: &WorkerClient) -> Result<(), String> {
    controller::toggle_clipboard(app, worker).await
}

pub fn handle_outside_click(app: &AppHandle, x: i32, y: i32) {
    controller::handle_outside_click(app, x, y)
}
