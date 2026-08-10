import assert from 'node:assert/strict'
import test from 'node:test'
import { useClipboardHistory } from './useClipboardHistory.js'

const dto = (id) => ({
  id,
  category: 'text',
  isPinned: false,
  isFavorite: false,
  format: { primary: { rawName: 'CF_UNICODETEXT', displayName: '文本' }, availableRawNames: [], totalBytes: 1 },
  preview: { type: 'text', text: id, isTruncated: false },
  capabilities: {}
})

test('历史状态保存 snapshot 和 cursor，并将分页 DTO 适配为卡片', async () => {
  const history = useClipboardHistory({
    api: {
      history: { list: async () => ({ items: [dto('one')], snapshotId: 'snapshot-1', nextCursor: 'cursor-2', hasMore: true }) },
      favorites: { list: async () => ({ items: [], snapshotId: 'favorites-1', hasMore: false }) },
      resources: { getUrl: async () => null, release: () => {} }
    }
  })

  await history.refresh('clipboard')

  assert.equal(history.clipboard.items.value[0].displayText, 'one')
  assert.equal(history.clipboard.snapshotId.value, 'snapshot-1')
  assert.equal(history.clipboard.nextCursor.value, 'cursor-2')
  assert.equal(history.clipboard.hasMore.value, true)
})

test('首页刷新失败时保留最后一次成功的卡片缓存', async () => {
  let calls = 0
  const history = useClipboardHistory({
    api: {
      history: {
        list: async () => {
          calls += 1
          if (calls === 1) return { items: [dto('cached')], snapshotId: 'snapshot-1', hasMore: false }
          throw { code: 'WORKER_UNAVAILABLE' }
        }
      },
      favorites: { list: async () => ({ items: [], snapshotId: 'favorites', hasMore: false }) },
      resources: { getUrl: async () => null, release: () => {} }
    }
  })

  await history.refresh('clipboard')
  await assert.rejects(history.refresh('clipboard'))

  assert.equal(history.clipboard.items.value[0].id, 'cached')
  assert.equal(history.clipboard.error.value.code, 'WORKER_UNAVAILABLE')
})

test('销毁历史状态时释放两套列表持有的资源并清空通信缓存', async () => {
  const releases = []
  let releasedAll = 0
  const history = useClipboardHistory({
    api: {
      history: { list: async () => ({ items: [{ ...dto('one'), preview: { type: 'image', thumbnail: { key: 'thumb', version: 'v1' }, width: 1, height: 1 } }], snapshotId: 'history', hasMore: false }) },
      favorites: { list: async () => ({ items: [], snapshotId: 'favorites', hasMore: false }) },
      resources: {
        getUrl: async () => 'blob:one',
        release: (...args) => releases.push(args),
        releaseAll: () => { releasedAll += 1 }
      }
    }
  })

  await history.refresh('clipboard')
  history.dispose()

  assert.deepEqual(releases, [['thumb', 'v1'], [undefined]])
  assert.equal(releasedAll, 1)
  assert.deepEqual(history.clipboard.items.value, [])
})
