export const createClipboardContextMenu = ({ transport } = {}) => {
  const subscribe = (event, listener) => transport.listen(event, ({ payload }) => listener(payload))
  return {
    open: (request) => transport.showContextMenu(request),
    hide: () => transport.hideContextMenu(),
    getTarget: () => transport.getContextTarget(),
    isPending: () => transport.getPopupMenuPending('clipboard-context-menu'),
    run: (command) => transport.runContextAction(command),
    events: {
      onTarget: (listener) => subscribe('clipboard-context-menu-target', listener),
      onClosed: (listener) => subscribe('clipboard-context-menu-closed', listener),
      onAction: (listener) => subscribe('clipboard-context-menu-action', listener)
    }
  }
}
