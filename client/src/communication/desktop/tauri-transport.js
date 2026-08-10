import { invoke } from '@tauri-apps/api/core'
import { listen } from '@tauri-apps/api/event'
import { getCurrentWindow } from '@tauri-apps/api/window'
import { DESKTOP_EVENT_TYPES } from './contracts.js'

const commandNames = Object.freeze({
  showMain: 'show_main',
  showClipboard: 'show_clipboard',
  hideCurrentWindow: 'hide_window',
  exitApp: 'exit_app',
  restartApp: 'restart_app',
  setHideOnFocusLoss: 'set_clipboard_hide_on_focus_loss',
  getPopupMenuPending: 'get_popup_menu_pending',
  syncPopupMenuLayout: 'sync_popup_menu_layout',
  getAppearanceTextFont: 'get_appearance_text_font',
  setAppearanceTextFont: 'set_appearance_text_font',
  resetAppearanceTextFont: 'reset_appearance_text_font'
})

const unwrap = (listener) => ({ payload }) => listener(payload)

export const createTauriDesktopTransport = ({
  call = invoke,
  subscribe = listen,
  currentWindow = getCurrentWindow
} = {}) => ({
  call,
  showMain: () => call(commandNames.showMain),
  showClipboard: () => call(commandNames.showClipboard),
  hideCurrentWindow: () => call(commandNames.hideCurrentWindow),
  minimizeCurrentWindow: () => currentWindow().minimize(),
  hideCurrentWindowNative: () => currentWindow().hide(),
  startResizeDragging: (direction) => currentWindow().startResizeDragging(direction),
  exitApp: () => call(commandNames.exitApp),
  restartApp: () => call(commandNames.restartApp),
  setHideOnFocusLoss: (enabled) => call(commandNames.setHideOnFocusLoss, { enabled }),
  getPopupMenuPending: (menu) => call(commandNames.getPopupMenuPending, { menu }),
  syncPopupMenuLayout: (request) => call(commandNames.syncPopupMenuLayout, { request }),
  listen: (event, listener) => subscribe(event, unwrap(listener)),
  onCurrentWindowFocusChanged: (listener) => currentWindow().onFocusChanged(({ payload }) => listener(payload)),
  onSoftRestart: (listener) => subscribe(DESKTOP_EVENT_TYPES.softRestart, unwrap(listener)),
  onTrayMenuRequested: (listener) => subscribe(DESKTOP_EVENT_TYPES.trayMenuRequested, unwrap(listener)),
  getAppearanceTextFont: () => call(commandNames.getAppearanceTextFont),
  setAppearanceTextFont: (fontFamily) => call(commandNames.setAppearanceTextFont, { fontFamily }),
  resetAppearanceTextFont: () => call(commandNames.resetAppearanceTextFont)
})
