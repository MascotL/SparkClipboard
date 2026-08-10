import { computed, ref } from 'vue'
import { clipboardHistoryApi, isSnapshotExpiredError } from '../api/clipboardHistory.js'
import { adaptClipboardCard, adaptClipboardCards } from '../adapters/clipboardCardAdapter.js'

const createCollectionState = () => ({
  items: ref([]),
  snapshotId: ref(null),
  nextCursor: ref(null),
  hasMore: ref(false),
  loading: ref(false),
  error: ref(null)
})

export const useClipboardHistory = ({ api = clipboardHistoryApi, adapt = adaptClipboardCard } = {}) => {
  const clipboard = createCollectionState()
  const favorites = createCollectionState()
  const isLoading = computed(() => clipboard.loading.value || favorites.loading.value)
  const hydrateResources = async (card) => {
    const [thumbnailUrl, iconUrl] = await Promise.all([
      api.resources?.getUrl(card.thumbnailKey, card.thumbnailVersion),
      api.resources?.getUrl(card.sourceApp?.iconKey)
    ])
    return {
      ...card,
      thumbnailUrl,
      sourceApp: card.sourceApp ? { ...card.sourceApp, iconUrl } : null
    }
  }

  const collectionFor = (source) => source === 'favorites' ? favorites : clipboard
  const listFor = (source) => source === 'favorites' ? api.favorites.list : api.history.list

  const releaseCardResources = (card) => {
    api.resources?.release(card.thumbnailKey, card.thumbnailVersion)
    api.resources?.release(card.sourceApp?.iconKey)
  }

  const reset = (source) => {
    const collection = collectionFor(source)
    collection.items.value.forEach(releaseCardResources)
    collection.items.value = []
    collection.snapshotId.value = null
    collection.nextCursor.value = null
    collection.hasMore.value = false
    collection.error.value = null
  }

  const load = async (source, request = {}, { resetPage = false } = {}) => {
    const collection = collectionFor(source)
    if (collection.loading.value) return
    if (!resetPage && !collection.hasMore.value && collection.snapshotId.value) return

    collection.loading.value = true
    collection.error.value = null

    try {
      const response = await listFor(source)({
        ...request,
        snapshotId: resetPage ? undefined : collection.snapshotId.value ?? undefined,
        cursor: resetPage ? undefined : collection.nextCursor.value ?? undefined
      })
      const cards = await Promise.all((response.items ?? []).map((item) => hydrateResources(adapt(item))))
      if (resetPage) {
        // 成功响应到达前继续展示旧缓存；避免短暂断线把窗口变成空白。
        collection.items.value.forEach(releaseCardResources)
        collection.items.value = cards
      } else {
        collection.items.value = [...collection.items.value, ...cards]
      }
      collection.snapshotId.value = response.snapshotId
      collection.nextCursor.value = response.nextCursor ?? null
      collection.hasMore.value = Boolean(response.hasMore)
      return response
    } catch (error) {
      if (isSnapshotExpiredError(error) && !resetPage) {
        collection.loading.value = false
        return load(source, request, { resetPage: true })
      }
      collection.error.value = error
      throw error
    } finally {
      collection.loading.value = false
    }
  }

  const refresh = (source, request = {}) => load(source, request, { resetPage: true })
  const loadMore = (source, request = {}) => load(source, request)

  const replace = (source, item) => {
    const collection = collectionFor(source)
    const card = adapt(item)
    void hydrateResources(card).then((hydrated) => {
      collection.items.value = collection.items.value.map((current) => current.id === hydrated.id ? hydrated : current)
    })
    collection.items.value = collection.items.value.map((current) => {
      if (current.id !== card.id) return current
      releaseCardResources(current)
      return card
    })
    return card
  }

  /**
   * Applies a `clip.committed` event to the in-memory collections so the panel
   * can show the latest clip immediately. Resource URLs are hydrated per item
   * in the background; a missing resource only degrades that card's thumbnail
   * or icon, never the list itself.
   */
  const applyCommitted = (item) => {
    const card = adapt(item)
    if (!card?.id) return false

    const hydrateCommittedCard = (source) => {
      const collection = collectionFor(source)
      const existingIndex = collection.items.value.findIndex((current) => current.id === card.id)
      if (existingIndex >= 0) {
        releaseCardResources(collection.items.value[existingIndex])
        collection.items.value.splice(existingIndex, 1)
      }
      const insertAfterPinned = collection.items.value.findLastIndex((current) => current.pinned)
      collection.items.value.splice(insertAfterPinned + 1, 0, card)
      void hydrateResources(card).then((hydrated) => {
        const index = collection.items.value.findIndex((current) => current.id === hydrated.id)
        if (index < 0) return
        releaseCardResources(collection.items.value[index])
        collection.items.value.splice(index, 1, hydrated)
      })
    }

    hydrateCommittedCard('clipboard')
    if (card.favorite) hydrateCommittedCard('favorites')
    return true
  }

  const refreshItem = async (source, id) => {
    return replace(source, await api.history.get(id))
  }

  const remove = (source, id) => {
    const collection = collectionFor(source)
    collection.items.value = collection.items.value.filter((item) => {
      if (item.id !== id) return true
      releaseCardResources(item)
      return false
    })
  }

  const setFavorite = async (source, id, value) => {
    const item = await api.history.setFavorite(id, value)
    replace('clipboard', item)
    if (!value) remove('favorites', id)
    else if (source === 'favorites') replace('favorites', item)
    return item
  }

  const setPinned = async (source, id, value) => {
    const item = await api.history.setPinned(id, value)
    replace(source, item)
    return item
  }

  const deleteItem = async (source, id) => {
    const result = await api.history.delete(id)
    remove(source, result.id)
    return result
  }

  const dispose = () => {
    reset('clipboard')
    reset('favorites')
    api.resources?.releaseAll?.()
  }

  return {
    clipboard,
    favorites,
    isLoading,
    refresh,
    loadMore,
    reset,
    replace,
    applyCommitted,
    refreshItem,
    remove,
    setFavorite,
    setPinned,
    deleteItem,
    dispose,
    adaptCards: adaptClipboardCards
  }
}
