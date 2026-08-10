const adaptPreview = (preview = {}) => {
  if (preview.type !== 'image') return preview
  const { thumbnailKey, thumbnailVersion, ...rest } = preview
  return {
    ...rest,
    thumbnail: thumbnailKey ? { key: thumbnailKey, version: thumbnailVersion ?? undefined } : undefined
  }
}

export const adaptWorkerClip = (item) => ({
  ...item,
  preview: adaptPreview(item?.preview)
})

export const adaptWorkerPage = (page = {}) => ({
  ...page,
  items: (page.items ?? []).map(adaptWorkerClip)
})
