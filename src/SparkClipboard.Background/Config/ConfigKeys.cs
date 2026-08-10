namespace SparkClipboard.Background.Config;

public static class ConfigKeys
{
    public const string ClipboardMonitoringEnabled = "clipboard.monitoring_enabled";
    public const string HistoryMaxItems = "history.max_items";
    public const string CaptureRawFormatNames = "capture.raw_format_names";
    public const string CaptureRawMaximumTotalBytes = "capture.raw_maximum_total_bytes";
    public const string CaptureExcludedSourceAppIds = "capture.excluded_source_app_ids";
    public const string CaptureTextSyncLoopProtectionEnabled = "capture.text_sync_loop_protection_enabled";
    public const string AppearanceTextFontFamily = "appearance.text_font_family";
    public const string HotkeyPopup = "hotkey.popup";
    public const string ClipboardActivationToggleHotkey = "clipboard.activation.toggle_hotkey";
    public const string ClipboardPresentationPositionMode = "clipboard.presentation.position_mode";
    public const string ClipboardPresentationLastClosedPlacement = "clipboard.presentation.last_closed_placement";
    public const string ClipboardNavigationMovePrevious = "clipboard.navigation.move_previous";
    public const string ClipboardNavigationMoveNext = "clipboard.navigation.move_next";
    public const string ClipboardNavigationMoveLeft = "clipboard.navigation.move_left";
    public const string ClipboardNavigationMoveRight = "clipboard.navigation.move_right";
    public const string ClipboardNavigationFocusNext = "clipboard.navigation.focus_next";
    public const string ClipboardNavigationFocusPrevious = "clipboard.navigation.focus_previous";
    public const string ClipboardNavigationActivate = "clipboard.navigation.activate";
    public const string ClipboardNavigationDismiss = "clipboard.navigation.dismiss";
    public const string ClipboardNavigationPreviewStart = "clipboard.navigation.preview_start";
    /// <summary>JSON ordered raw clipboard-format names used only to select a card's presentation.</summary>
    public const string DisplayPrimaryFormatOrder = "display.primary_format_order";
}
