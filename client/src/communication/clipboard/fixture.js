import { createClipboardCommunication } from './client.js'

// Temporary development/test fixture. It models the public communication API,
// not the private Tauri or Worker protocol.
export const createClipboardCommunicationFixture = (overrides = {}) => {
  const calls = []
  const listeners = new Map()
  const invoke = async (method, ...args) => {
    calls.push({ method, args })
    if (typeof overrides[method] === 'function') return overrides[method](...args)
    return undefined
  }
  const transport = {
    listHistory: async (request) => invoke('listHistory', request) ?? { items: [], snapshotId: null, nextCursor: null, hasMore: false },
    listFavorites: async (request) => invoke('listFavorites', request) ?? { items: [], snapshotId: null, nextCursor: null, hasMore: false },
    getItem: (id) => invoke('getItem', id),
    readResource: (key) => invoke('readResource', key),
    getFileEntryIcon: async (clipId, entryId) => invoke('getFileEntryIcon', clipId, entryId) ?? { entryId, exists: false, icon: null },
    setFavorite: (id, value) => invoke('setFavorite', id, value),
    setPinned: (id, value) => invoke('setPinned', id, value),
    delete: (id) => invoke('delete', id),
    pasteToPreviousFocus: (id) => invoke('pasteToPreviousFocus', id),
    pasteText: (text) => invoke('pasteText', text),
    getNavigationBindings: () => invoke('getNavigationBindings'),
    copyAsPlainText: (id) => invoke('copyAsPlainText', id),
    openLink: (id) => invoke('openLink', id),
    searchWeb: (id) => invoke('searchWeb', id),
    revealOriginal: (id) => invoke('revealOriginal', id),
    hide: () => invoke('hide'),
    beginClipboardEditing: () => invoke('beginClipboardEditing'),
    endClipboardEditing: () => invoke('endClipboardEditing'),
    showContextMenu: (request) => invoke('showContextMenu', request),
    hideContextMenu: () => invoke('hideContextMenu'),
    getContextTarget: () => invoke('getContextTarget'),
    getPopupMenuPending: (menu) => invoke('getPopupMenuPending', menu),
    runContextAction: (command) => invoke('runContextAction', command),
    listen: async (event, listener) => {
      const group = listeners.get(event) ?? new Set()
      group.add(listener)
      listeners.set(event, group)
      return () => group.delete(listener)
    }
  }

  return {
    communication: createClipboardCommunication({ transport }),
    calls,
    emit: (event, payload) => {
      for (const listener of listeners.get(event) ?? []) listener({ payload })
    },
    clearCalls: () => calls.splice(0, calls.length)
  }
}
