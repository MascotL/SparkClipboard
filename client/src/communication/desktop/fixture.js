import { createDesktopCommunication } from './client.js'

export const createDesktopCommunicationFixture = (overrides = {}) => {
  const calls = []
  const listeners = new Map()
  const invoke = async (method, ...args) => {
    calls.push({ method, args })
    if (typeof overrides[method] === 'function') return overrides[method](...args)
    return undefined
  }
  const listen = async (event, listener) => {
    const group = listeners.get(event) ?? new Set()
    group.add(listener)
    listeners.set(event, group)
    return () => group.delete(listener)
  }
  const transport = {
    showMain: () => invoke('showMain'),
    showClipboard: () => invoke('showClipboard'),
    hideCurrentWindow: () => invoke('hideCurrentWindow'),
    minimizeCurrentWindow: () => invoke('minimizeCurrentWindow'),
    hideCurrentWindowNative: () => invoke('hideCurrentWindowNative'),
    startResizeDragging: (direction) => invoke('startResizeDragging', direction),
    setHideOnFocusLoss: (enabled) => invoke('setHideOnFocusLoss', enabled),
    exitApp: () => invoke('exitApp'),
    restartApp: () => invoke('restartApp'),
    getPopupMenuPending: (menu) => invoke('getPopupMenuPending', menu),
    syncPopupMenuLayout: (request) => invoke('syncPopupMenuLayout', request),
    listen,
    onCurrentWindowFocusChanged: (listener) => listen('current-window-focus-changed', (focused) => listener(focused))
  }

  return {
    communication: createDesktopCommunication({ transport }),
    calls,
    emit: (event, payload) => {
      for (const listener of listeners.get(event) ?? []) listener(payload)
    },
    clearCalls: () => calls.splice(0, calls.length)
  }
}
