import assert from 'node:assert/strict'
import test from 'node:test'
import { createClipboardCommunication } from '../../../communication/clipboard/index.js'

test('历史查询只将契约请求转发给对应 Tauri command', async () => {
  const calls = []
  const api = createClipboardCommunication({ transport: {
    listHistory: async (request) => {
      calls.push({ command: 'list_clipboard_history', payload: { request } })
      return { items: [], snapshotId: 'snapshot-1', hasMore: false }
    }
  } })

  await api.history.list({ pageSize: 50, categories: ['text'], keyword: 'hello' })

  assert.deepEqual(calls, [{
    command: 'list_clipboard_history',
    payload: { request: { pageSize: 50, categories: ['text'], keyword: 'hello' } }
  }])
})
