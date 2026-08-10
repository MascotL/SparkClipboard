namespace SparkClipboard.Background.Config;

internal static class ConfigCatalog
{
    internal static readonly ConfigEntry[] Entries =
    [
        new(ConfigKeys.ClipboardMonitoringEnabled, "clipboard", null, "true"), new(ConfigKeys.HistoryMaxItems, "history", null, "500"),
        new(ConfigKeys.CaptureRawFormatNames, "capture", null, "[]"), new(ConfigKeys.CaptureRawMaximumTotalBytes, "capture", null, "104857600"), new(ConfigKeys.CaptureExcludedSourceAppIds, "capture", null, "[]"), new(ConfigKeys.CaptureTextSyncLoopProtectionEnabled, "capture", null, "false"),
        new(ConfigKeys.HotkeyPopup, "hotkey", null, "Ctrl+Shift+V"),
        new(ConfigKeys.ClipboardActivationToggleHotkey, "clipboard.activation", null, "Shift+V"),
        new(ConfigKeys.ClipboardPresentationPositionMode, "clipboard.presentation", null, "caret"),
        new(ConfigKeys.ClipboardPresentationLastClosedPlacement, "clipboard.presentation.state", null, null),
        new(ConfigKeys.ClipboardNavigationMovePrevious, "clipboard.navigation", null, "ArrowUp"),
        new(ConfigKeys.ClipboardNavigationMoveNext, "clipboard.navigation", null, "ArrowDown"),
        new(ConfigKeys.ClipboardNavigationMoveLeft, "clipboard.navigation", null, "ArrowLeft"),
        new(ConfigKeys.ClipboardNavigationMoveRight, "clipboard.navigation", null, "ArrowRight"),
        new(ConfigKeys.ClipboardNavigationFocusNext, "clipboard.navigation", null, "Tab"),
        new(ConfigKeys.ClipboardNavigationFocusPrevious, "clipboard.navigation", null, "Shift+Tab"),
        new(ConfigKeys.ClipboardNavigationActivate, "clipboard.navigation", null, "Enter"),
        new(ConfigKeys.ClipboardNavigationDismiss, "clipboard.navigation", null, "Escape"),
        new(ConfigKeys.ClipboardNavigationPreviewStart, "clipboard.navigation", null, "Space"),
        new(ConfigKeys.AppearanceTextFontFamily, "appearance", null, AppearanceConfigurationService.DefaultTextFontFamily),
        new(ConfigKeys.DisplayPrimaryFormatOrder, "display", null, "[\"CF_HDROP\",\"SparkClipboard File Data\",\"PNG\",\"CF_DIB\",\"HTML Format\",\"Rich Text Format\",\"CF_UNICODETEXT\",\"CF_TEXT\"]")
    ];
}
