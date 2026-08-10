import assert from 'node:assert/strict'
import test from 'node:test'
import { adaptClipboardCard } from './clipboardCardAdapter.js'

test('文本 DTO 仅映射展示摘要，不暴露原始内容', () => {
  const card = adaptClipboardCard({
    id: 'clip-1',
    category: 'text',
    isPinned: false,
    isFavorite: false,
    createdAt: '2026-08-03T12:34:56.000Z',
    format: { primary: { rawName: 'CF_UNICODETEXT' }, availableRawNames: [], totalBytes: 12 },
    preview: { type: 'text', text: '展示摘要', isTruncated: true },
    capabilities: { canPaste: true, canCopyAsPlainText: true, canRevealOriginal: false, hasRecoveryCopy: false, canOpenLink: false, canSearchWeb: true }
  })

  assert.equal(card.displayText, '展示摘要')
  assert.equal(card.format, '纯文本')
  assert.equal(card.formatTone, 'text')
  assert.equal(card.previewIsTruncated, true)
  assert.equal('content' in card, false)
})

test('文件 DTO 映射存在状态与恢复提示，不映射绝对路径', () => {
  const card = adaptClipboardCard({
    id: 'clip-2',
    category: 'file',
    isPinned: true,
    isFavorite: true,
    format: { primary: { rawName: 'CF_HDROP' }, availableRawNames: [], totalBytes: 20 },
    preview: {
      type: 'file',
      totalCount: 35,
      shownCount: 2,
      hasMore: true,
      entries: [
        { entryId: 'clip-2:0', name: '方案.docx', type: 'file', extension: 'docx', exists: false },
        { entryId: 'clip-2:1', name: '资料', type: 'directory', extension: null, exists: true }
      ]
    },
    capabilities: { canPaste: true, canCopyAsPlainText: false, canRevealOriginal: true, hasRecoveryCopy: true, canOpenLink: false, canSearchWeb: false }
  })

  assert.equal(card.mediaKind, 'file')
  assert.equal(card.mediaText, '方案.docx')
  assert.equal(card.mediaDeleted, true)
  assert.equal(card.canRecover, true)
  assert.equal(card.fileCount, 35)
  assert.deepEqual(card.fileEntries, [
    { entryId: 'clip-2:0', name: '方案.docx', type: 'file', extension: 'docx', exists: false },
    { entryId: 'clip-2:1', name: '资料', type: 'directory', extension: null, exists: true }
  ])
  assert.equal('mediaPath' in card, false)
})

test('图片和来源应用只保留 Worker 资源 key，不信任本地文件 URI', () => {
  const card = adaptClipboardCard({
    id: 'clip-3',
    category: 'image',
    isPinned: false,
    isFavorite: false,
    format: { primary: { rawName: 'PNG' }, availableRawNames: [], totalBytes: 20 },
    preview: { type: 'image', thumbnail: { key: 'thumbnail:3:abc', version: 'v1' }, width: 10, height: 20, rawByteSize: 315508 },
    sourceApp: { id: 'paint', name: '画图', icon16Key: 'source-icon:abc.png' },
    capabilities: {}
  })

  assert.equal(card.thumbnailKey, 'thumbnail:3:abc')
  assert.equal(card.thumbnailVersion, 'v1')
  assert.equal(card.format, '图片')
  assert.equal(card.formatTone, 'image')
  assert.equal(card.imageRawByteSize, 315508)
  assert.equal(card.thumbnailUrl, null)
  assert.equal(card.sourceApp.iconKey, 'source-icon:abc.png')
  assert.equal(card.sourceApp.iconUrl, null)
})
