import { CLIPBOARD_EVENT_TYPES } from './frontend-contract.js'

const unwrap = (listener) => ({ payload }) => listener(payload)

export const createWorkerEventBridge = ({ transport, changedDebounceMs = 150 } = {}) => {
  const subscribe = (event, listener) => transport.listen(event, unwrap(listener))

  const onChanged = async (listener) => {
    let timer = 0
    let latest
    const unlisten = await subscribe(CLIPBOARD_EVENT_TYPES.changed, (payload) => {
      latest = payload
      if (timer) clearTimeout(timer)
      timer = setTimeout(() => {
        timer = 0
        listener(latest)
      }, changedDebounceMs)
    })
    return () => {
      if (timer) clearTimeout(timer)
      unlisten()
    }
  }

  return {
    onChanged,
    onCommitted: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.committed, listener),
    onUpdated: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.updated, listener),
    onDeleted: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.deleted, listener),
    onResynced: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.resynced, listener),
    onNavigation: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.navigation, listener),
    onNavigationBindingsChanged: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.navigationBindingsChanged, listener),
    onWindowShown: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.windowShown, listener),
    onWindowHidden: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.windowHidden, listener),
    // Panel names are the frozen public contract; window names remain aliases
    // for already-migrated Vue code during this release.
    onPanelShown: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.windowShown, listener),
    onPanelHidden: (listener) => subscribe(CLIPBOARD_EVENT_TYPES.windowHidden, listener)
  }
}
