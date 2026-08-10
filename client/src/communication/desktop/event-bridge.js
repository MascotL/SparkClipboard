import { DESKTOP_EVENT_TYPES } from './contracts.js'

export const createDesktopEventBridge = ({ transport }) => ({
  onSoftRestart: (listener) => transport.listen(DESKTOP_EVENT_TYPES.softRestart, listener),
  onTrayMenuRequested: (listener) => transport.listen(DESKTOP_EVENT_TYPES.trayMenuRequested, listener)
})
