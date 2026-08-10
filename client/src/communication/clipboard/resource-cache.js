const toCacheKey = (key, version) => `${key}::${version ?? ''}`

const decodeBase64 = (value) => Uint8Array.from(atob(value), (character) => character.charCodeAt(0))

export const createResourceCache = ({ readResource, createObjectUrl = URL.createObjectURL, revokeObjectUrl = URL.revokeObjectURL } = {}) => {
  const entries = new Map()

  const getUrl = async (key, version) => {
    if (!key || typeof readResource !== 'function') return null
    const cacheKey = toCacheKey(key, version)
    let entry = entries.get(cacheKey)
    if (!entry) {
      entry = { references: 0, url: null, promise: Promise.resolve(readResource(key))
        .then(({ mimeType, dataBase64 }) => {
          if (typeof mimeType !== 'string' || typeof dataBase64 !== 'string') return null
          const blob = new Blob([decodeBase64(dataBase64)], { type: mimeType })
          entry.url = createObjectUrl(blob)
          return entry.url
        })
        .catch(() => null) }
      entries.set(cacheKey, entry)
    }
    entry.references += 1
    return entry.promise
  }

  const release = (key, version) => {
    const cacheKey = toCacheKey(key, version)
    const entry = entries.get(cacheKey)
    if (!entry) return
    entry.references -= 1
    if (entry.references <= 0) {
      if (entry.url) revokeObjectUrl(entry.url)
      entries.delete(cacheKey)
    }
  }

  const releaseAll = () => {
    for (const entry of entries.values()) if (entry.url) revokeObjectUrl(entry.url)
    entries.clear()
  }

  return { getUrl, release, releaseAll }
}
