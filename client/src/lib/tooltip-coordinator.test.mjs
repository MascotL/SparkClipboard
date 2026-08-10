import assert from 'node:assert/strict'
import test from 'node:test'
import { createTooltipCoordinator } from './tooltip-coordinator.js'

test('同一个窗口的 Tooltip 协调器一次只保留一个活动气泡', () => {
  const tooltips = createTooltipCoordinator()
  tooltips.open('toolbar:search')
  tooltips.open('emoji:recent')

  assert.equal(tooltips.activeId.value, 'emoji:recent')
  assert.equal(tooltips.isOpen('toolbar:search'), false)
  assert.equal(tooltips.isOpen('emoji:recent'), true)
})

test('窗口失活后阻止残留焦点重新打开 Tooltip，直到用户再次移动鼠标', () => {
  const tooltips = createTooltipCoordinator()

  tooltips.open('toolbar:favorites')
  tooltips.suspend()
  tooltips.open('toolbar:favorites')

  assert.equal(tooltips.activeId.value, null)
  assert.equal(tooltips.isOpen('toolbar:favorites'), false)

  tooltips.resume()
  tooltips.open('toolbar:favorites')

  assert.equal(tooltips.isOpen('toolbar:favorites'), true)
})
