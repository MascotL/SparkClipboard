const formatPresentation = (rawName) => ({
  CF_TEXT: { label: '纯文本', tone: 'text' },
  CF_UNICODETEXT: { label: '纯文本', tone: 'text' },
  'Rich Text Format': { label: '富文本', tone: 'text' },
  'HTML Format': { label: 'HTML', tone: 'html' },
  PNG: { label: '图片', tone: 'image' },
  CF_DIB: { label: '图片', tone: 'image' },
  CF_HDROP: { label: '文件', tone: 'file' },
  'SparkClipboard File Data': { label: '文件', tone: 'file' }
}[rawName] ?? { label: '其他', tone: 'other' })

const adaptPreview = (item) => {
  if (item.preview?.type === 'image') {
    return {
      displayText: `${item.preview.width} × ${item.preview.height}`,
      mediaKind: 'image',
      mediaText: `${item.preview.width} × ${item.preview.height}`,
      imageWidth: item.preview.width ?? 1,
      imageHeight: item.preview.height ?? 1,
      imageRawByteSize: Number.isFinite(item.preview.rawByteSize) ? item.preview.rawByteSize : null,
      imageAspectRatio: Math.max(0.01, (item.preview.width ?? 1) / Math.max(item.preview.height ?? 1, 1)),
      thumbnailKey: item.preview.thumbnail?.key ?? null,
      thumbnailVersion: item.preview.thumbnail?.version ?? null,
      thumbnailUrl: null,
      mediaDeleted: false,
      previewIsTruncated: false,
      canRecover: false
    }
  }

  if (item.preview?.type === 'file') {
    const fileEntries = (Array.isArray(item.preview.entries) ? item.preview.entries : [])
      .slice(0, 2)
      .filter((entry) => typeof entry?.entryId === 'string' && typeof entry?.name === 'string')
      .map((entry) => ({
        entryId: entry.entryId,
        name: entry.name,
        type: entry.type === 'directory' ? 'directory' : 'file',
        extension: typeof entry.extension === 'string' ? entry.extension : null,
        exists: entry.exists !== false
      }))
    const firstEntry = fileEntries[0]
    return {
      displayText: firstEntry?.name ?? `${item.preview.totalCount} 个项目`,
      mediaKind: 'file',
      mediaText: firstEntry?.name ?? `${item.preview.totalCount} 个项目`,
      fileEntries,
      fileCount: Number.isFinite(item.preview.totalCount) ? Math.max(0, item.preview.totalCount) : fileEntries.length,
      mediaDeleted: fileEntries.some((entry) => !entry.exists),
      previewIsTruncated: item.preview.hasMore,
      canRecover: Boolean(fileEntries.some((entry) => !entry.exists) && item.capabilities?.hasRecoveryCopy)
    }
  }

  return {
    displayText: item.preview?.text ?? '',
    mediaKind: null,
    mediaText: null,
    mediaDeleted: false,
    previewIsTruncated: Boolean(item.preview?.isTruncated),
    canRecover: false
  }
}

export const adaptClipboardCard = (item) => {
  const rawName = item.format?.primary?.rawName
  const format = formatPresentation(rawName)
  return {
  id: item.id,
  category: item.category,
  createdAt: item.createdAt,
  favoritedAt: item.favoritedAt,
  pinned: Boolean(item.isPinned),
  favorite: Boolean(item.isFavorite),
  format: format.label,
  formatTone: format.tone,
  formatRawName: rawName ?? null,
  sourceApp: item.sourceApp
    ? { id: item.sourceApp.id, name: item.sourceApp.name, iconKey: item.sourceApp.icon16Key ?? null, iconUrl: null }
    : null,
  capabilities: item.capabilities ?? {},
  ...adaptPreview(item)
  }
}

export const adaptClipboardCards = (items = []) => items.map(adaptClipboardCard)
