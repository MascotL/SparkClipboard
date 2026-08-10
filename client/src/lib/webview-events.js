let contextMenuBound = false

export function setupWebViewEvents() {
  if (contextMenuBound) return
  contextMenuBound = true

  window.addEventListener('contextmenu', (event) => {
    event.preventDefault()

    const payload = {
      action: 'window:context-menu',
      x: event.clientX,
      y: event.clientY
    }

    window.chrome?.webview?.postMessage?.(payload)
    window.webkit?.messageHandlers?.sparkClipboard?.postMessage?.(payload)
    window.dispatchEvent(new CustomEvent('sparkclipboard:context-menu', { detail: payload }))
  }, { capture: true })

  window.addEventListener('keydown', (event) => {
    const isDevToolsShortcut = event.key === 'F12'
      || (event.ctrlKey && event.shiftKey && ['I', 'J', 'C'].includes(event.key.toUpperCase()))

    if (isDevToolsShortcut) {
      event.preventDefault()
      event.stopImmediatePropagation()
    }
  }, { capture: true })
}
