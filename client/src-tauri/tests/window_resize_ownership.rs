#[test]
fn window_resizing_is_owned_by_the_dom_resize_handles() {
    let lib = include_str!("../src/lib.rs");
    let config = include_str!("../tauri.conf.json");
    let guard = include_str!("../src/visual_resize_guard.rs");

    assert!(lib.contains("visual_resize_guard"));
    assert!(config.matches("\"resizable\": true").count() >= 2);
    assert!(guard.contains("TAURI_DRAG_RESIZE_BORDERS"));
    assert!(guard.contains("WM_NCHITTEST"));
    assert!(guard.contains("HTCLIENT"));
    assert!(!guard.contains("HTLEFT"));
    assert!(!guard.contains("HTTOPLEFT"));
    assert!(config.contains("\"label\": \"main\", \"title\": \"SparkClipboard\", \"url\": \"index.html\", \"width\": 950, \"height\": 620, \"minWidth\": 900, \"minHeight\": 620, \"maxWidth\": 1200, \"maxHeight\": 800"));
    assert!(config.contains("\"maximizable\": false"));
    assert!(lib.contains("set_clipboard_hide_on_focus_loss"));
    assert!(lib.contains("ClipboardFocusBehavior"));
}

#[test]
fn clipboard_item_context_menu_is_an_independent_window() {
    let lib = include_str!("../src/lib.rs");
    let capabilities = include_str!("../capabilities/default.json");
    let page = include_str!("../../src/windows/clipboard/App.vue");
    let menu = include_str!("../../src/windows/clipboard-context-menu/App.vue");
    let menu_main = include_str!("../../src/windows/clipboard-context-menu/main.js");

    assert!(lib.contains("WebviewWindowBuilder::new"));
    assert!(lib.contains("clipboard-context-menu.html"));
    assert!(lib.contains(".owner(&clipboard)"));
    assert!(lib.contains("sync_popup_menu_layout"));
    assert!(lib.contains("POPUP_SHADOW_INSET"));
    assert!(lib.contains("monitor_from_point"));
    assert!(lib.contains("get_popup_menu_pending"));
    assert!(capabilities.contains("\"clipboard-context-menu\""));
    assert!(capabilities.contains("core:webview:deny-internal-toggle-devtools"));
    assert!(lib.contains("show_clipboard_context_menu"));
    assert!(lib.contains("run_clipboard_context_action"));
    assert!(lib.contains("ClipboardContextTarget"));
    assert!(lib.contains("clipboard-context-menu-action"));
    assert!(page.contains("clipboardCommunication.contextMenu.open"));
    assert!(!page.contains("<ContextMenu"));
    assert!(menu.contains("clipboardCommunication.contextMenu.run"));
    assert!(menu.contains("buildClipboardContextMenu"));
    assert!(menu_main.contains("setupWebViewEvents()"));
}
