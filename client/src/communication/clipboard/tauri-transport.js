import { invoke } from '@tauri-apps/api/core'
import { listen } from '@tauri-apps/api/event'

const commandNames = Object.freeze({
  listHistory: 'list_clipboard_history',
  listFavorites: 'list_clipboard_favorites',
  getItem: 'get_clip_item',
  readResource: 'read_clipboard_resource',
  getFileEntryIcon: 'get_clip_file_entry_icon',
  setFavorite: 'set_clip_favorite',
  setPinned: 'set_clip_pinned',
  delete: 'delete_clip',
  pasteToPreviousFocus: 'paste_clip_to_previous_focus',
  pasteTextToPreviousFocus: 'paste_text_to_previous_focus',
  getNavigationBindings: 'get_navigation_bindings',
  copyAsPlainText: 'copy_clip_as_plain_text',
  openLink: 'open_clip_link',
  searchWeb: 'search_clip_web',
  revealOriginal: 'reveal_clip_original',
  hideWindow: 'hide_window'
})

export const createTauriClipboardTransport = ({ call = invoke, subscribe = listen } = {}) => ({
  listHistory: (request) => call(commandNames.listHistory, { request }),
  listFavorites: (request) => call(commandNames.listFavorites, { request }),
  getItem: (id) => call(commandNames.getItem, { id }),
  readResource: (key) => call(commandNames.readResource, { key }),
  getFileEntryIcon: (clipId, entryId) => call(commandNames.getFileEntryIcon, { clipId, entryId }),
  setFavorite: (id, value) => call(commandNames.setFavorite, { id, value }),
  setPinned: (id, value) => call(commandNames.setPinned, { id, value }),
  delete: (id) => call(commandNames.delete, { id }),
  pasteToPreviousFocus: (id) => call(commandNames.pasteToPreviousFocus, { id }),
  pasteText: (text) => call(commandNames.pasteTextToPreviousFocus, { text }),
  getNavigationBindings: () => call(commandNames.getNavigationBindings),
  copyAsPlainText: (id) => call(commandNames.copyAsPlainText, { id }),
  openLink: (id) => call(commandNames.openLink, { id }),
  searchWeb: (id) => call(commandNames.searchWeb, { id }),
  revealOriginal: (id) => call(commandNames.revealOriginal, { id }),
  hide: () => call(commandNames.hideWindow),
  beginClipboardEditing: () => call('begin_clipboard_editing'),
  endClipboardEditing: () => call('end_clipboard_editing'),
  showContextMenu: (request) => call('show_clipboard_context_menu', { request }),
  hideContextMenu: () => call('hide_clipboard_context_menu'),
  getContextTarget: () => call('get_clipboard_context_target'),
  getPopupMenuPending: (menu) => call('get_popup_menu_pending', { menu }),
  runContextAction: (command) => call('run_clipboard_context_action', { command }),
  listen: (event, listener) => subscribe(event, listener)
})
