import assert from 'node:assert/strict'
import test from 'node:test'
import { CLIPBOARD_EVENT_TYPES, isClipboardNavigationEvent } from './frontend-contract.js'
import { createClipboardCommunicationFixture } from './fixture.js'

test('fixture exposes the public paste action and records only its semantic call', async () => {
  const fixture = createClipboardCommunicationFixture()

  await fixture.communication.history.pasteToPreviousFocus('42')

  assert.deepEqual(fixture.calls, [{ method: 'pasteToPreviousFocus', args: ['42'] }])
})

test('fixture emits public navigation events without a Tauri host', async () => {
  const fixture = createClipboardCommunicationFixture()
  const received = []
  const unlisten = await fixture.communication.events.onNavigation((event) => received.push(event))
  const event = { source: 'keyboard', action: 'moveNext', repeat: true }

  fixture.emit(CLIPBOARD_EVENT_TYPES.navigation, event)

  assert.deepEqual(received, [event])
  assert.equal(isClipboardNavigationEvent(event), true)
  assert.equal(isClipboardNavigationEvent({ source: 'keyboard', action: 'unknown' }), false)
  unlisten()
})

test('fixture exposes the committed-clip event without a Tauri host', async () => {
  const fixture = createClipboardCommunicationFixture()
  const received = []
  const unlisten = await fixture.communication.events.onCommitted((event) => received.push(event))
  const event = { changeVersion: 12, commit: 'insert', item: { id: '42', category: 'text' } }

  fixture.emit(CLIPBOARD_EVENT_TYPES.committed, event)

  assert.deepEqual(received, [event])
  unlisten()
})

test('fixture exposes the clipboard window hidden lifecycle event', async () => {
  const fixture = createClipboardCommunicationFixture()
  let count = 0
  const unlisten = await fixture.communication.events.onWindowHidden(() => { count += 1 })

  fixture.emit(CLIPBOARD_EVENT_TYPES.windowHidden)

  assert.equal(count, 1)
  unlisten()
})

test('fixture supports the navigation binding bridge without a native host', async () => {
  const bindings = {
    movePrevious: [{ key: 'ArrowUp' }], moveNext: [{ key: 'ArrowDown' }],
    moveLeft: [{ key: 'ArrowLeft' }], moveRight: [{ key: 'ArrowRight' }],
    confirm: [{ key: 'Enter' }], dismiss: [{ key: 'Escape' }],
    focusNext: [{ key: 'Tab' }], focusPrevious: [{ key: 'Tab', shift: true }]
  }
  const fixture = createClipboardCommunicationFixture({ getNavigationBindings: async () => bindings })

  assert.deepEqual(await fixture.communication.navigation.getBindings(), bindings)
})
