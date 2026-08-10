export { clipboardCommunication as clipboardHistoryApi } from '../../../communication/clipboard/index.js'
export const isSnapshotExpiredError = (error) => error?.code === 'SNAPSHOT_EXPIRED'
