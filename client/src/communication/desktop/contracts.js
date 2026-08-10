export const DESKTOP_EVENT_TYPES = Object.freeze({
  softRestart: 'app-soft-restart',
  trayMenuRequested: 'tray-menu-requested'
})

export const DESKTOP_MENU_NAMES = Object.freeze(['tray-menu', 'clipboard-context-menu'])

export const desktopCommunicationError = (code, message) => ({ code, message })

export const assertBoolean = (value, name) => {
  if (typeof value !== 'boolean') {
    throw desktopCommunicationError('INVALID_REQUEST', `${name} must be a boolean.`)
  }
  return value
}

export const assertMenuName = (menu) => {
  if (!DESKTOP_MENU_NAMES.includes(menu)) {
    throw desktopCommunicationError('INVALID_REQUEST', `Unknown popup menu '${menu}'.`)
  }
  return menu
}

export const assertPopupLayoutRequest = (request) => {
  if (!request || typeof request !== 'object' || Array.isArray(request)) {
    throw desktopCommunicationError('INVALID_REQUEST', 'popup layout request must be an object.')
  }
  if (typeof request.menu !== 'string') {
    throw desktopCommunicationError('INVALID_REQUEST', 'popup layout request.menu is required.')
  }
  assertMenuName(request.menu)
  for (const name of ['contentWidth', 'contentHeight', 'scaleFactor']) {
    if (request[name] !== undefined && (!Number.isFinite(request[name]) || request[name] <= 0)) {
      throw desktopCommunicationError('INVALID_REQUEST', `${name} must be a positive number.`)
    }
  }
  return request
}

export const normalizeDesktopCommunicationError = (error) => {
  if (error?.code && typeof error.message === 'string') return error
  return desktopCommunicationError(
    'DESKTOP_HOST_UNAVAILABLE',
    typeof error === 'string' ? error : error?.message ?? 'Desktop host operation failed.'
  )
}
