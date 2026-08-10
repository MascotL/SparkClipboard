import { assertBoolean, assertClipId, assertFileIconRequest, assertListRequest, communicationError, normalizeCommunicationError } from './contracts.js'
import { isClipboardNavigationBindings } from './frontend-contract.js'
import { createClipboardContextMenu } from './context-menu.js'
import { createWorkerEventBridge } from './event-bridge.js'
import { createResourceCache } from './resource-cache.js'
import { createTauriClipboardTransport } from './tauri-transport.js'
import { adaptWorkerClip, adaptWorkerPage } from './worker-adapter.js'

const invoke = async (operation) => {
  try { return await operation() } catch (error) { throw normalizeCommunicationError(error) }
}

export const createClipboardCommunication = ({ transport = createTauriClipboardTransport() } = {}) => {
  const events = createWorkerEventBridge({ transport })
  const resources = createResourceCache({ readResource: (key) => invoke(() => transport.readResource(assertClipId(key))) })
  const item = async (id) => {
    const response = await invoke(() => transport.getItem(assertClipId(id)))
    return adaptWorkerClip(response.item)
  }
  const update = async (method, id, value) => {
    const response = await invoke(() => transport[method](assertClipId(id), assertBoolean(value, 'value')))
    return adaptWorkerClip(response.item)
  }
  const action = (method, id) => invoke(() => transport[method](assertClipId(id)))
  const fileIcons = {
    getUrl: async (request) => {
      const { clipId, entryId } = assertFileIconRequest(request)
      const result = await invoke(() => transport.getFileEntryIcon(clipId, entryId))
      if (result?.entryId !== entryId || typeof result?.exists !== 'boolean') {
        throw communicationError('COMMUNICATION_PROTOCOL_ERROR', 'Worker returned an invalid file icon response.')
      }
      if (!result.icon) return { url: null, exists: result.exists, release: () => {} }
      if (typeof result.icon.key !== 'string' || !result.icon.key.startsWith('file-icon:') || typeof result.icon.version !== 'string') {
        throw communicationError('COMMUNICATION_PROTOCOL_ERROR', 'Worker returned an invalid file icon descriptor.')
      }
      const url = await resources.getUrl(result.icon.key, result.icon.version)
      let released = false
      return {
        url,
        exists: result.exists,
        release: () => {
          if (released) return
          released = true
          resources.release(result.icon.key, result.icon.version)
        }
      }
    },
    releaseAll: () => resources.releaseAll()
  }
  return {
    history: {
      list: async (request = {}) => adaptWorkerPage(await invoke(() => transport.listHistory(assertListRequest(request)))),
      get: item,
      setFavorite: (id, value) => update('setFavorite', id, value),
      setPinned: (id, value) => update('setPinned', id, value),
      delete: (id) => action('delete', id),
      // `paste` used to mean only clipboard restoration. New code must use the
      // explicit semantic operation, which succeeds only after Ctrl+V is sent.
      pasteToPreviousFocus: (id) => action('pasteToPreviousFocus', id),
      copyAsPlainText: (id) => action('copyAsPlainText', id),
      openLink: (id) => action('openLink', id),
      searchWeb: (id) => action('searchWeb', id),
      revealOriginal: (id) => action('revealOriginal', id)
    },
    favorites: { list: async (request = {}) => adaptWorkerPage(await invoke(() => transport.listFavorites(assertListRequest(request)))) },
    resources,
    fileIcons,
    window: {
      beginClipboardEditing: () => invoke(() => transport.beginClipboardEditing()),
      endClipboardEditing: () => invoke(() => transport.endClipboardEditing()),
      hide: () => invoke(() => transport.hide()),
      pasteText: (text) => invoke(() => transport.pasteText(text))
    },
    navigation: {
      getBindings: async () => {
        const bindings = await invoke(() => transport.getNavigationBindings())
        if (!isClipboardNavigationBindings(bindings)) {
          throw communicationError('COMMUNICATION_PROTOCOL_ERROR', 'Navigation bindings have an invalid shape.')
        }
        return bindings
      }
    },
    events,
    contextMenu: createClipboardContextMenu({ transport })
  }
}

export const clipboardCommunication = createClipboardCommunication()
