//! Single source of truth for window lifecycle state.

use std::sync::{
    atomic::{AtomicBool, Ordering},
    Mutex,
};

#[derive(Default)]
pub struct WindowStateStore {
    pub clipboard_visible: AtomicBool,
    pub clipboard_pinned: AtomicBool,
    pub clipboard_editing: AtomicBool,
    pub tray_menu_visible: AtomicBool,
    pub context_menu_visible: AtomicBool,
    /// The foreground window saved while the clipboard panel is in editing
    /// mode; restored when editing ends.
    pub editing_previous_window: Mutex<Option<isize>>,
}

impl WindowStateStore {
    pub fn should_auto_hide_clipboard(&self) -> bool {
        !self.clipboard_pinned.load(Ordering::Relaxed)
            && self.clipboard_visible.load(Ordering::Relaxed)
    }
}
