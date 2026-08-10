import assert from 'node:assert/strict'
import test from 'node:test'
import { createClipboardCommunication } from './client.js'

test('focus-preserving paste uses only the semantic transport operation', async () => {
  const calls = []
  const communication = createClipboardCommunication({
    transport: {
      pasteToPreviousFocus: async (id) => calls.push(id)
    }
  })

  await communication.history.pasteToPreviousFocus('42')

  assert.deepEqual(calls, ['42'])
  assert.equal('paste' in communication.history, false)
})

test('file icon API hides Worker resource keys when no icon is available', async () => {
  const calls = []
  const communication = createClipboardCommunication({
    transport: {
      getFileEntryIcon: async (clipId, entryId) => {
        calls.push({ clipId, entryId })
        return { entryId, exists: false, icon: null }
      }
    }
  })

  const icon = await communication.fileIcons.getUrl({ clipId: '42', entryId: '42:0' })

  assert.deepEqual(calls, [{ clipId: '42', entryId: '42:0' }])
  assert.deepEqual(Object.keys(icon).sort(), ['exists', 'release', 'url'])
  assert.equal(icon.url, null)
  assert.equal(icon.exists, false)
  icon.release()
})

test('file icon API rejects a response for a different file entry', async () => {
  const communication = createClipboardCommunication({
    transport: {
      getFileEntryIcon: async () => ({ entryId: '42:1', exists: true, icon: null })
    }
  })

  await assert.rejects(
    communication.fileIcons.getUrl({ clipId: '42', entryId: '42:0' }),
    (error) => error?.code === 'COMMUNICATION_PROTOCOL_ERROR'
  )
})
