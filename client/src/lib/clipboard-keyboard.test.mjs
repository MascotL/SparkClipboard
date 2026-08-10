import assert from 'node:assert/strict'
import test from 'node:test'
import { DEFAULT_CLIPBOARD_SHORTCUTS, createInstanceId, createRepeatGate, cycleIndex, moveIndex, shortcutMatches } from './clipboard-keyboard.js'

test('默认快捷键能匹配页面切换和搜索', () => {
  assert.equal(shortcutMatches({ key: 'Tab' }, DEFAULT_CLIPBOARD_SHORTCUTS.nextPanel), true)
  assert.equal(shortcutMatches({ key: 's', ctrlKey: true }, DEFAULT_CLIPBOARD_SHORTCUTS.openSearch), true)
  assert.equal(shortcutMatches({ key: 's' }, DEFAULT_CLIPBOARD_SHORTCUTS.openSearch), false)
})

test('列表选择在首尾保持在有效范围内', () => {
  assert.equal(moveIndex(0, -1, 4), 0)
  assert.equal(moveIndex(1, 1, 4), 2)
  assert.equal(moveIndex(3, 1, 4), 3)
})

test('页面切换在首尾循环', () => {
  assert.equal(cycleIndex(2, 1, 3), 0)
  assert.equal(cycleIndex(0, -1, 3), 2)
  assert.equal(cycleIndex(1, 1, 3), 2)
})

test('相同内容在不同表情分组有不同的稳定实例 ID', () => {
  assert.notEqual(
    createInstanceId('emoji', 'recent', 0, '1f600'),
    createInstanceId('emoji', 'smileys', 0, '1f600')
  )
})

test('长按方向键按固定节奏重复，换方向或重新按下立即响应', () => {
  const gate = createRepeatGate(80)

  assert.equal(gate.shouldHandle({ key: 'ArrowDown', repeat: false }, 0), true)
  assert.equal(gate.shouldHandle({ key: 'ArrowDown', repeat: true }, 40), false)
  assert.equal(gate.shouldHandle({ key: 'ArrowDown', repeat: true }, 80), true)
  assert.equal(gate.shouldHandle({ key: 'ArrowUp', repeat: true }, 90), true)
  assert.equal(gate.shouldHandle({ key: 'ArrowUp', repeat: false }, 100), true)
})
