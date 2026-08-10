import {
  assertBoolean,
  assertMenuName,
  assertPopupLayoutRequest,
  normalizeDesktopCommunicationError
} from './contracts.js'
import { createDesktopEventBridge } from './event-bridge.js'
import { createTauriDesktopTransport } from './tauri-transport.js'

const invoke = async (operation) => {
  try {
    return await operation()
  } catch (error) {
    throw normalizeDesktopCommunicationError(error)
  }
}

export const createDesktopCommunication = ({ transport = createTauriDesktopTransport() } = {}) => {
  const events = createDesktopEventBridge({ transport })

  return {
    window: {
      showMain: () => invoke(() => transport.showMain()),
      showClipboard: () => invoke(() => transport.showClipboard()),
      hideCurrent: () => invoke(() => transport.hideCurrentWindow()),
      minimizeCurrent: () => invoke(() => transport.minimizeCurrentWindow()),
      hideCurrentNative: () => invoke(() => transport.hideCurrentWindowNative()),
      startResizeDragging: (direction) => invoke(() => transport.startResizeDragging(direction)),
      setHideOnFocusLoss: (enabled) => invoke(() => transport.setHideOnFocusLoss(assertBoolean(enabled, 'enabled'))),
      events: {
        onFocusChanged: (listener) => transport.onCurrentWindowFocusChanged(listener)
      }
    },
    app: {
      exit: () => invoke(() => transport.exitApp()),
      restart: () => invoke(() => transport.restartApp())
    },
    tray: {
      events: {
        onRequested: events.onTrayMenuRequested
      }
    },
    popup: {
      isPending: (menu) => invoke(() => transport.getPopupMenuPending(assertMenuName(menu))),
      syncLayout: (request) => invoke(() => transport.syncPopupMenuLayout(assertPopupLayoutRequest(request)))
    },
    events: {
      onSoftRestart: events.onSoftRestart
    }
  }
}

export const desktopCommunication = createDesktopCommunication()
