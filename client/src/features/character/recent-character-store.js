export const RECENT_CHARACTER_STORAGE_KEY = 'sparkclipboard:recent-characters:v1'
export const MAX_RECENT_CHARACTERS = 48

const CHARACTER_KINDS = ['emoji', 'symbol']

const emptyState = () => ({
  emoji: [],
  symbol: []
})

const isCharacterKind = (kind) => CHARACTER_KINDS.includes(kind)

const normalizeIds = (value, limit = MAX_RECENT_CHARACTERS) => {
  if (!Array.isArray(value)) return []

  return [...new Set(
    value.filter((id) => typeof id === 'string' && id.trim().length > 0)
  )].slice(0, limit)
}

export const normalizeRecentCharacterState = (value, limit = MAX_RECENT_CHARACTERS) => ({
  emoji: normalizeIds(value?.emoji, limit),
  symbol: normalizeIds(value?.symbol, limit)
})

export const parseRecentCharacterState = (rawValue, limit = MAX_RECENT_CHARACTERS) => {
  if (typeof rawValue !== 'string' || rawValue.trim().length === 0) {
    return emptyState()
  }

  try {
    return normalizeRecentCharacterState(JSON.parse(rawValue), limit)
  } catch {
    return emptyState()
  }
}

export const serializeRecentCharacterState = (value, limit = MAX_RECENT_CHARACTERS) =>
  JSON.stringify(normalizeRecentCharacterState(value, limit))

export const addRecentCharacterId = (ids, id, limit = MAX_RECENT_CHARACTERS) => {
  if (typeof id !== 'string' || id.trim().length === 0) {
    return normalizeIds(ids, limit)
  }

  return [id, ...normalizeIds(ids, limit).filter((existingId) => existingId !== id)]
    .slice(0, limit)
}

export const removeUnknownCharacterIds = (ids, validIds, limit = MAX_RECENT_CHARACTERS) => {
  const validIdSet = validIds instanceof Set ? validIds : new Set(validIds ?? [])
  return normalizeIds(ids, limit).filter((id) => validIdSet.has(id))
}

const getDefaultStorage = () => {
  if (typeof window === 'undefined') return null

  try {
    return window.localStorage
  } catch {
    return null
  }
}

export const createRecentCharacterStore = (storage = getDefaultStorage(), limit = MAX_RECENT_CHARACTERS) => {
  let state = emptyState()

  const load = () => {
    let rawValue = null

    try {
      rawValue = storage?.getItem(RECENT_CHARACTER_STORAGE_KEY)
    } catch {
      rawValue = null
    }

    state = parseRecentCharacterState(rawValue, limit)
    return { ...state, emoji: [...state.emoji], symbol: [...state.symbol] }
  }

  const save = () => {
    try {
      storage?.setItem(RECENT_CHARACTER_STORAGE_KEY, serializeRecentCharacterState(state, limit))
    } catch {
      // Private browsing policies or unavailable WebView storage should not
      // prevent the character picker from working in memory.
    }
  }

  const record = (kind, id) => {
    if (!isCharacterKind(kind)) return load()

    state = {
      ...state,
      [kind]: addRecentCharacterId(state[kind], id, limit)
    }
    save()
    return { ...state, emoji: [...state.emoji], symbol: [...state.symbol] }
  }

  const prune = (kind, validIds) => {
    if (!isCharacterKind(kind)) return load()

    state = {
      ...state,
      [kind]: removeUnknownCharacterIds(state[kind], validIds, limit)
    }
    save()
    return { ...state, emoji: [...state.emoji], symbol: [...state.symbol] }
  }

  return {
    load,
    record,
    prune
  }
}
