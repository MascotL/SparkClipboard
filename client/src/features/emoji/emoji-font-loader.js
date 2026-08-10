const FONT_FAMILY = 'SparkClipboard Emoji'
const FONT_PROBE = '😀🫠🫨🪿'
const fontUrl = new URL('fonts/NotoColorEmoji.ttf', document.baseURI).href

let state = 'idle'
let fontPromise = null
let error = null
let fontFace = null
const listeners = new Set()

const notify = () => {
  const snapshot = getEmojiFontState()
  listeners.forEach((listener) => listener(snapshot))
}

export const getEmojiFontState = () => ({ state, error, family: FONT_FAMILY })

export const subscribeEmojiFont = (listener) => {
  listeners.add(listener)
  listener(getEmojiFontState())
  return () => listeners.delete(listener)
}

export const loadEmojiFont = () => {
  if (state === 'ready') return Promise.resolve(FONT_FAMILY)
  if (fontPromise) return fontPromise

  if (!('FontFace' in window) || !document.fonts?.add || !document.fonts?.load) {
    state = 'failed'
    error = new Error('FONT_LOADING_UNSUPPORTED')
    notify()
    return Promise.reject(error)
  }

  state = 'loading'
  error = null
  notify()

  fontFace ??= new FontFace(
    FONT_FAMILY,
    `url("${fontUrl}") format("truetype")`,
    { style: 'normal', weight: '400', display: 'block' }
  )
  document.fonts.add(fontFace)

  fontPromise = fontFace.load().then(async () => {
    await document.fonts.load(`32px "${FONT_FAMILY}"`, FONT_PROBE)
    state = 'ready'
    notify()
    return FONT_FAMILY
  }).catch((cause) => {
    state = 'failed'
    error = cause
    fontPromise = null
    fontFace = null
    notify()
    throw cause
  })

  return fontPromise
}
