import assert from 'node:assert/strict'
import test from 'node:test'
import { createWorkerEventBridge } from './event-bridge.js'

test('clipboard.changed is coalesced before it reaches the UI', async () => {
  let callback
  const events = createWorkerEventBridge({
    changedDebounceMs: 1,
    transport: {
      listen: async (_event, listener) => {
        callback = listener
        return () => {}
      }
    }
  })
  const received = []
  const unlisten = await events.onChanged((payload) => received.push(payload))

  callback({ payload: { id: 'one' } })
  callback({ payload: { id: 'two' } })
  await new Promise((resolve) => setTimeout(resolve, 10))

  assert.deepEqual(received, [{ id: 'two' }])
  unlisten()
})

test('clip.committed delivers the committed card payload immediately', async () => {
  let callback
  const events = createWorkerEventBridge({
    transport: {
      listen: async (event, listener) => {
        assert.equal(event, 'clip.committed')
        callback = listener
        return () => {}
      }
    }
  })
  const received = []
  const unlisten = await events.onCommitted((payload) => received.push(payload))

  callback({ payload: { changeVersion: 12, commit: 'insert', item: { id: '42' } } })

  assert.deepEqual(received, [{ changeVersion: 12, commit: 'insert', item: { id: '42' } }])
  unlisten()
})

test('clipboard-navigation delivers the host payload unchanged', async () => {
  let callback
  const events = createWorkerEventBridge({
    transport: {
      listen: async (event, listener) => {
        assert.equal(event, 'clipboard-navigation')
        callback = listener
        return () => {}
      }
    }
  })

  const received = []
  await events.onNavigation((payload) => received.push(payload))
  callback({ payload: { action: 'moveNext', repeat: false, source: 'keyboard' } })

  assert.deepEqual(received, [{ action: 'moveNext', repeat: false, source: 'keyboard' }])
})
