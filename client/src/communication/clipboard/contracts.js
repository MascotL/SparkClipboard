export const COMMUNICATION_ERROR_CODES = new Set([
  'WORKER_UNAVAILABLE', 'WORKER_CONNECT_TIMEOUT', 'WORKER_STOPPING',
  'COMMUNICATION_PROTOCOL_ERROR', 'SNAPSHOT_EXPIRED', 'NOT_FOUND',
  'CAPABILITY_NOT_AVAILABLE', 'CLIPBOARD_BUSY', 'DATABASE_BUSY',
  'FILE_MISSING', 'RESOURCE_NOT_FOUND', 'RESOURCE_TOO_LARGE', 'INTERNAL_ERROR',
  'FOCUS_TARGET_UNAVAILABLE', 'INPUT_INJECTION_BLOCKED', 'PASTE_IN_PROGRESS'
])

export const communicationError = (code, message) => ({ code, message })

export const assertClipId = (id) => {
  if (typeof id !== 'string' || !id.trim()) throw communicationError('INVALID_REQUEST', 'id must be a non-empty string.')
  return id
}

export const assertBoolean = (value, name) => {
  if (typeof value !== 'boolean') throw communicationError('INVALID_REQUEST', `${name} must be a boolean.`)
  return value
}

export const assertFileIconRequest = (request) => {
  if (!request || typeof request !== 'object' || Array.isArray(request)) {
    throw communicationError('INVALID_REQUEST', 'file icon request must be an object.')
  }
  return {
    clipId: assertClipId(request.clipId),
    entryId: assertClipId(request.entryId)
  }
}

export const assertListRequest = (request = {}) => {
  if (!request || typeof request !== 'object' || Array.isArray(request)) {
    throw communicationError('INVALID_REQUEST', 'request must be an object.')
  }
  if (request.pageSize !== undefined && (!Number.isInteger(request.pageSize) || request.pageSize < 1 || request.pageSize > 100)) {
    throw communicationError('INVALID_REQUEST', 'pageSize must be an integer between 1 and 100.')
  }
  return request
}

export const normalizeCommunicationError = (error) => {
  if (error?.code && COMMUNICATION_ERROR_CODES.has(error.code)) return error
  if (error?.code === 'INVALID_REQUEST') return error
  return communicationError('INTERNAL_ERROR', error?.message ?? 'Communication request failed.')
}
