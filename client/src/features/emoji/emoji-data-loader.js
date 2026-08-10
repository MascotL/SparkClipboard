let state = 'idle'
let dataPromise = null
let data = null
let error = null
const listeners = new Set()

const notify = () => {
  const snapshot = getEmojiDataState()
  listeners.forEach((listener) => listener(snapshot))
}

export const getEmojiDataState = () => ({ state, error })

export const getEmojiData = () => data

export const subscribeEmojiData = (listener) => {
  listeners.add(listener)
  listener(getEmojiDataState())
  return () => listeners.delete(listener)
}

export const loadEmojiData = () => {
  if (state === 'ready') return Promise.resolve(data)
  if (dataPromise) return dataPromise

  state = 'loading'
  error = null
  notify()

  dataPromise = Promise.all([
    import('emojibase-data/zh/compact.json'),
    import('emojibase-data/zh/messages.json')
  ]).then(([dataModule, messagesModule]) => {
    data = {
      emojiData: dataModule.default,
      emojiMessages: messagesModule.default
    }
    state = 'ready'
    notify()
    return data
  }).catch((cause) => {
    state = 'failed'
    error = cause
    dataPromise = null
    notify()
    throw cause
  })

  return dataPromise
}
