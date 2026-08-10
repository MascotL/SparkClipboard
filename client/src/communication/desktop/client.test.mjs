import assert from 'node:assert/strict'
import test from 'node:test'
import { createDesktopCommunication } from './client.js'

test('desktop commands use semantic window and app operations', async () => {
  const calls = []
  const communication = createDesktopCommunication({
    transport: {
      showMain: async () => calls.push('showMain'),
      showClipboard: async () => calls.push('showClipboard'),
      hideCurrentWindow: async () => calls.push('hideCurrentWindow'),
      minimizeCurrentWindow: async () => calls.push('minimizeCurrentWindow'),
      hideCurrentWindowNative: async () => calls.push('hideCurrentWindowNative'),
      startResizeDragging: async (direction) => calls.push(['startResizeDragging', direction]),
      setHideOnFocusLoss: async (enabled) => calls.push(['setHideOnFocusLoss', enabled]),
      exitApp: async () => calls.push('exitApp'),
      restartApp: async () => calls.push('restartApp'),
      onCurrentWindowFocusChanged: async () => () => {},
      listen: async () => () => {},
      getPopupMenuPending: async () => false,
      syncPopupMenuLayout: async () => undefined
    }
  })

  await communication.window.showMain()
  await communication.window.showClipboard()
  await communication.window.hideCurrent()
  await communication.window.setHideOnFocusLoss(true)
  await communication.app.restart()
  await communication.app.exit()

  assert.deepEqual(calls, [
    'showMain',
    'showClipboard',
    'hideCurrentWindow',
    ['setHideOnFocusLoss', true],
    'restartApp',
    'exitApp'
  ])
})

test('desktop communication validates popup requests and booleans', async () => {
  const calls = []
  const communication = createDesktopCommunication({
    transport: {
      setHideOnFocusLoss: async (enabled) => calls.push(enabled),
      getPopupMenuPending: async (menu) => calls.push(menu),
      syncPopupMenuLayout: async (request) => calls.push(request),
      onCurrentWindowFocusChanged: async () => () => {},
      listen: async () => () => {}
    }
  })

  await communication.window.setHideOnFocusLoss(false)
  await communication.popup.isPending('tray-menu')
  await communication.popup.syncLayout({
    menu: 'tray-menu',
    contentWidth: 64,
    contentHeight: 48,
    scaleFactor: 1
  })

  assert.deepEqual(calls, [
    false,
    'tray-menu',
    { menu: 'tray-menu', contentWidth: 64, contentHeight: 48, scaleFactor: 1 }
  ])
  await assert.rejects(communication.window.setHideOnFocusLoss('true'), (error) => error?.code === 'INVALID_REQUEST')
  await assert.rejects(communication.popup.isPending('unknown'), (error) => error?.code === 'INVALID_REQUEST')
})
