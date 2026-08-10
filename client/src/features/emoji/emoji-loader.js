import {
  getEmojiData,
  getEmojiDataState,
  loadEmojiData,
  subscribeEmojiData
} from './emoji-data-loader.js'
import {
  getEmojiFontState,
  loadEmojiFont,
  subscribeEmojiFont
} from './emoji-font-loader.js'

let idleHandle = null
let disposed = false
const listeners = new Set()

const snapshot = () => ({
  font: getEmojiFontState(),
  data: getEmojiDataState(),
  ready: getEmojiFontState().state === 'ready' && getEmojiDataState().state === 'ready'
})

const notify = () => {
  const value = snapshot()
  listeners.forEach((listener) => listener(value))
}

const scheduleIdle = (callback, timeout = 1500) => {
  if (typeof window.requestIdleCallback === 'function') {
    return { kind: 'idle', id: window.requestIdleCallback(callback, { timeout }) }
  }
  return { kind: 'timeout', id: window.setTimeout(callback, 250) }
}

const clearIdle = () => {
  if (!idleHandle) return
  if (idleHandle.kind === 'idle') window.cancelIdleCallback?.(idleHandle.id)
  else window.clearTimeout(idleHandle.id)
  idleHandle = null
}

const beginPrewarm = () => {
  idleHandle = null
  if (disposed) return

  // Keep the font request ahead of JSON parsing. Both promises are deduplicated.
  void loadEmojiFont().catch(() => {})
  idleHandle = scheduleIdle(() => {
    idleHandle = null
    if (!disposed) void loadEmojiData().catch(() => {})
  }, 1800)
}

export const emojiLoader = {
  getState: snapshot,
  getData: getEmojiData,
  subscribe(listener) {
    listeners.add(listener)
    listener(snapshot())
    return () => listeners.delete(listener)
  },
  prewarm() {
    if (disposed || idleHandle || snapshot().ready) return
    idleHandle = scheduleIdle(beginPrewarm)
  },
  ensureReady() {
    clearIdle()
    return Promise.all([loadEmojiFont(), loadEmojiData()])
  },
  cancelPendingPrewarm() {
    clearIdle()
  },
  dispose() {
    disposed = true
    clearIdle()
  }
}

subscribeEmojiFont(notify)
subscribeEmojiData(notify)
