import assert from 'node:assert/strict'
import test from 'node:test'
import {
  MAX_RECENT_CHARACTERS,
  RECENT_CHARACTER_STORAGE_KEY,
  addRecentCharacterId,
  createRecentCharacterStore,
  normalizeRecentCharacterState,
  parseRecentCharacterState,
  removeUnknownCharacterIds,
  serializeRecentCharacterState
} from './recent-character-store.js'

const createMemoryStorage = (initialValue = null) => {
  let value = initialValue

  return {
    getItem: () => value,
    setItem: (_key, nextValue) => {
      value = nextValue
    },
    getValue: () => value
  }
}

test('没有本地记录时返回两个空列表', () => {
  const storage = createMemoryStorage()
  const store = createRecentCharacterStore(storage)

  assert.deepEqual(store.load(), { emoji: [], symbol: [] })
  assert.equal(storage.getValue(), null)
})

test('读取时会去重、过滤非法值并限制数量', () => {
  const state = normalizeRecentCharacterState({
    emoji: ['1F600', '1F600', '', 123, '1F44D'],
    symbol: ['symbol-U+FF0C']
  })

  assert.deepEqual(state, {
    emoji: ['1F600', '1F44D'],
    symbol: ['symbol-U+FF0C']
  })
})

test('损坏的 JSON 会恢复为空列表', () => {
  assert.deepEqual(parseRecentCharacterState('{broken'), { emoji: [], symbol: [] })
})

test('新增记录会置顶并去重', () => {
  assert.deepEqual(
    addRecentCharacterId(['1F44D', '1F600'], '1F600'),
    ['1F600', '1F44D']
  )
})

test('Emoji 和符号记录互不影响并会持久化', () => {
  const storage = createMemoryStorage()
  const store = createRecentCharacterStore(storage)

  store.load()
  store.record('emoji', '1F600')
  store.record('symbol', 'symbol-U+FF0C')

  assert.deepEqual(store.load(), {
    emoji: ['1F600'],
    symbol: ['symbol-U+FF0C']
  })
  assert.equal(storage.getItem(RECENT_CHARACTER_STORAGE_KEY) !== null, true)
})

test('超过上限时淘汰最旧记录', () => {
  const ids = Array.from({ length: MAX_RECENT_CHARACTERS }, (_, index) => String(index))

  assert.deepEqual(
    addRecentCharacterId(ids, 'new'),
    ['new', ...ids.slice(0, -1)]
  )
})

test('可以清理数据源中已经不存在的 ID', () => {
  assert.deepEqual(
    removeUnknownCharacterIds(['a', 'b', 'c'], new Set(['a', 'c'])),
    ['a', 'c']
  )
})

test('序列化结果保持统一的数据结构', () => {
  assert.equal(
    serializeRecentCharacterState({ emoji: ['1F600'], symbol: [] }),
    '{"emoji":["1F600"],"symbol":[]}'
  )
})
