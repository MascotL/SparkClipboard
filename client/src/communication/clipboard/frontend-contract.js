// Public, frontend-safe names for the clipboard communication module. These
// constants intentionally contain no Tauri command, Pipe, HWND, or Worker data.

export const CLIPBOARD_EVENT_TYPES = Object.freeze({
  changed: 'clipboard.changed',
  committed: 'clip.committed',
  updated: 'clip.updated',
  deleted: 'clip.deleted',
  resynced: 'connection.resynced',
  navigation: 'clipboard-navigation',
  navigationBindingsChanged: 'clipboard-navigation-bindings-changed',
  windowShown: 'clipboard-window-shown',
  windowHidden: 'clipboard-window-hidden'
})

export const CLIPBOARD_NAVIGATION_ACTIONS = Object.freeze([
  'movePrevious', 'moveNext', 'moveLeft', 'moveRight', 'confirm', 'dismiss',
  'focusNext', 'focusPrevious', 'previewStart', 'previewEnd'
])

export const isClipboardNavigationEvent = (event) => Boolean(
  event
  && event.source === 'keyboard'
  && CLIPBOARD_NAVIGATION_ACTIONS.includes(event.action)
  && (event.repeat === undefined || typeof event.repeat === 'boolean')
)

export const isClipboardNavigationBindings = (bindings) => Boolean(
  bindings && typeof bindings === 'object'
  && CLIPBOARD_NAVIGATION_ACTIONS.filter((action) => action !== 'previewStart' && action !== 'previewEnd')
    .every((action) => Array.isArray(bindings[action]) && bindings[action].every((binding) => (
      binding && typeof binding.key === 'string' && binding.key.length > 0
    )))
)
