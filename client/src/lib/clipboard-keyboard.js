export const DEFAULT_CLIPBOARD_SHORTCUTS = Object.freeze({
  nextPanel: { key: 'Tab' },
  previousPanel: { key: 'Tab', shiftKey: true },
  openSearch: { key: 's', ctrlKey: true },
  goBack: { key: 'Backspace' },
  confirm: { key: 'Enter' }
})

export const shortcutMatches = (event, shortcut) => (
  event.key.toLowerCase() === shortcut.key.toLowerCase()
  && Boolean(event.ctrlKey) === Boolean(shortcut.ctrlKey)
  && Boolean(event.shiftKey) === Boolean(shortcut.shiftKey)
  && Boolean(event.altKey) === Boolean(shortcut.altKey)
  && Boolean(event.metaKey) === Boolean(shortcut.metaKey)
)

export const moveIndex = (index, delta, length) => {
  if (length <= 0) return -1
  return Math.max(0, Math.min(length - 1, index + delta))
}

export const cycleIndex = (index, delta, length) => {
  if (length <= 0) return -1
  return (index + delta + length) % length
}

export const createRepeatGate = (minimumInterval = 80) => {
  let lastKey = null
  let lastHandledAt = Number.NEGATIVE_INFINITY

  return {
    shouldHandle(event, now = performance.now()) {
      if (!event.repeat || event.key !== lastKey) {
        lastKey = event.key
        lastHandledAt = now
        return true
      }

      if (now - lastHandledAt < minimumInterval) return false

      lastHandledAt = now
      return true
    }
  }
}

export const createInstanceId = (section, group, index, sourceId) =>
  `${section}:${group}:${index}:${sourceId}`
