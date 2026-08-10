import assert from 'node:assert/strict'
import test from 'node:test'
import { createDesktopEventBridge } from './event-bridge.js'

test('desktop events preserve payloads and return unlisten functions', async () => {
  let callback
  let removed = false
  const events = createDesktopEventBridge({
    transport: {
      listen: async (event, listener) => {
        assert.equal(event, 'app-soft-restart')
        callback = listener
        return () => { removed = true }
      }
    }
  })

  const received = []
  const unlisten = await events.onSoftRestart((payload) => received.push(payload))
  callback({ reason: 'worker-restarted' })
  unlisten()

  assert.deepEqual(received, [{ reason: 'worker-restarted' }])
  assert.equal(removed, true)
})
