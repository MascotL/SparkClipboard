<template>
  <span ref="mediaContentRef" v-if="item.mediaKind === 'image'" class="clipboard-media-content" data-format="image">
    <span
      class="clipboard-media-preview"
      :class="{
        'is-image': true,
        'is-min-width-cropped': imageNeedsMinWidthCrop,
        'is-max-width-cropped': imageNeedsMaxWidthCrop
      }"
      :style="imagePreviewStyle"
    >
      <img v-if="item.thumbnailUrl" :src="item.thumbnailUrl" alt="" />
      <span v-else class="clipboard-media-placeholder">
        <Icon :icon="questionMark" />
      </span>
    </span>
    <span class="clipboard-media-copy is-image-meta">
      <span>{{ imageDimensions }}</span>
      <span>{{ imageSize }}</span>
    </span>
  </span>
  <span v-else-if="item.mediaKind === 'file'" class="clipboard-file-list">
    <span v-for="(entry, index) in fileEntries" :key="entry.entryId" class="clipboard-file-list-entry" :data-missing="entry.exists ? undefined : 'true'">
      <img v-if="fileIconUrls[entry.entryId]" class="clipboard-file-list-icon" :src="fileIconUrls[entry.entryId]" alt="" />
      <Icon
        v-else
        class="clipboard-file-list-icon"
        :icon="entry.type === 'directory' ? folderIcon : fileIcon"
      />
      <span
        class="clipboard-file-list-name"
        :title="entry.name"
        :ref="fileNameElementRef(entry.entryId)"
      >
        <span class="clipboard-file-list-name-text">{{ displayedFileName(entry) }}</span>
        <span v-if="hasMoreFileEntries && index === fileEntries.length - 1" class="clipboard-file-list-more" aria-label="还有更多文件">&nbsp;…</span>
      </span>
    </span>
  </span>
  <span v-else class="clipboard-context-text">
    {{ item.displayText }}
  </span>
  <ClipboardFormatTag
    v-if="item.mediaKind === 'file' && item.previewIsTruncated"
    class="clipboard-file-count-tag"
    :format="String(item.fileCount ?? 0)"
    tone="other"
  />
  <span v-if="hasMeta" class="clipboard-context-meta" :class="{ 'is-tag-only': !item.createdAt }">
    <span class="clipboard-context-meta-primary">
      <span v-if="item.sourceApp?.iconUrl" class="clipboard-source-app-icon" :title="item.sourceApp.name">
        <img :src="item.sourceApp.iconUrl" alt="" />
      </span>
      <ClipboardFormatTag v-if="item.format" :format="item.format" :tone="item.formatTone" />
    </span>
    <time :datetime="item.createdAt">{{ relativeTime }}</time>
  </span>
</template>

<script setup>
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { Icon } from '@iconify/vue'
import { clipboardCommunication } from '../../../communication/clipboard/index.js'
import ClipboardFormatTag from './ClipboardFormatTag.vue'
import { formatClipboardRelativeTime } from '../utils/formatClipboardTime'
import questionMark from '@iconify-icons/mdi/question-mark'

const fileIcon = {
  width: 80,
  height: 80,
  body: '<g fill="none"><path fill="#bcc8d9" fill-rule="evenodd" d="M45.17 15.176a4 4 0 0 0-2.828-1.171L24 14.003a4 4 0 0 0-4 4v44a4 4 0 0 0 4 4h32a4 4 0 0 0 4-4V31.66a4 4 0 0 0-1.172-2.83l-.2-.2c.459.527.09 1.37-.628 1.37H48a4 4 0 0 1-4-4V16c0-.71.826-1.08 1.353-.642z" clip-rule="evenodd"/><path fill="#c2cee0" d="M58.586 28.586L45.414 15.414A.828.828 0 0 0 44 16v10a4 4 0 0 0 4 4h10a.828.828 0 0 0 .586-1.414"/></g>'
}

const folderIcon = {
  width: 80,
  height: 80,
  body: '<g fill="none"><path fill="#f2994a" fill-rule="evenodd" d="M16 17a4 4 0 0 0-4 4v38a4 4 0 0 0 4 4h48a4 4 0 0 0 4-4V29a4 4 0 0 0-4-4H35.4c-.367 0-.711-.177-.924-.475l-.34-.474l-.376-.526l-.377-.525l-3.099-4.329A4 4 0 0 0 27.032 17z" clip-rule="evenodd"/><rect width="56" height="38" x="12" y="25" fill="#f2c94c" rx="4"/></g>'
}

const props = defineProps({
  item: {
    type: Object,
    required: true
  }
})

const mediaContentRef = ref(null)
const mediaContentWidth = ref(0)
const fileIconUrls = ref({})
const fileDisplayNames = ref({})
let mediaResizeObserver
let fileNameResizeObserver
let fileNameAnimationFrame = 0
const fileIconReleases = new Map()
const fileNameElements = new Map()
const fileNameRefCallbacks = new Map()
let fileIconRequest = 0
let fileIconClipId = null

const fileEntries = computed(() => Array.isArray(props.item.fileEntries) ? props.item.fileEntries : [])
const hasMoreFileEntries = computed(() => props.item.previewIsTruncated && fileEntries.value.length > 0)

const releaseFileIcons = () => {
  for (const release of fileIconReleases.values()) release()
  fileIconReleases.clear()
  fileIconUrls.value = {}
  fileIconClipId = null
}

const loadFileIcons = async () => {
  const request = ++fileIconRequest
  const clipId = props.item.id
  if (props.item.mediaKind !== 'file' || !clipId) {
    releaseFileIcons()
    return
  }

  if (fileIconClipId !== clipId) {
    releaseFileIcons()
    fileIconClipId = clipId
  }

  const visibleEntryIds = new Set(fileEntries.value.map((entry) => entry.entryId))
  for (const [entryId, release] of fileIconReleases) {
    if (visibleEntryIds.has(entryId)) continue
    release()
    fileIconReleases.delete(entryId)
  }

  const existingUrls = { ...fileIconUrls.value }
  for (const entryId of Object.keys(existingUrls)) {
    if (!visibleEntryIds.has(entryId)) delete existingUrls[entryId]
  }
  fileIconUrls.value = existingUrls

  const entriesToLoad = fileEntries.value.filter((entry) => !fileIconReleases.has(entry.entryId))
  if (entriesToLoad.length === 0) return

  const loadedIcons = await Promise.all(entriesToLoad.map(async (entry) => {
    try {
      const icon = await clipboardCommunication.fileIcons.getUrl({ clipId, entryId: entry.entryId })
      return { entryId: entry.entryId, icon }
    } catch {
      // 图标是可选展示资源；失败时保留通用文件/目录图标。
      return null
    }
  }))

  if (request !== fileIconRequest || fileIconClipId !== clipId) {
    for (const loaded of loadedIcons) loaded?.icon.release()
    return
  }

  const urls = { ...fileIconUrls.value }
  for (const loaded of loadedIcons) {
    if (!loaded) continue
    urls[loaded.entryId] = loaded.icon.url
    fileIconReleases.set(loaded.entryId, loaded.icon.release)
  }
  fileIconUrls.value = urls
}

const measureText = (element, text) => {
  const context = document.createElement('canvas').getContext('2d')
  context.font = getComputedStyle(element).font
  return context.measureText(text).width
}

const fitTextEnd = (element, text, width) => {
  let start = 0
  let end = text.length
  while (start < end) {
    const middle = Math.ceil((start + end) / 2)
    if (measureText(element, text.slice(-middle)) <= width) start = middle
    else end = middle - 1
  }
  return text.slice(-start)
}

const getFileSuffix = (entry) => {
  const name = entry.name
  const extension = entry.extension && name.toLocaleLowerCase().endsWith(entry.extension.toLocaleLowerCase())
    ? entry.extension
    : ''
  const tailLength = Math.min(name.length, Math.max(extension.length, extension.length + 8))
  return name.slice(-tailLength)
}

const getResponsiveFileName = (element, entry, reservesMoreMarker) => {
  const name = entry.name
  const availableWidth = element.clientWidth - (reservesMoreMarker ? measureText(element, '\u00a0…') : 0)
  if (!availableWidth || measureText(element, name) <= availableWidth) return name

  const ellipsis = '…'
  const preferredSuffix = getFileSuffix(entry)
  const suffixBudget = availableWidth - measureText(element, ellipsis) - measureText(element, name.slice(0, 1))
  const suffix = fitTextEnd(element, preferredSuffix, Math.max(0, suffixBudget))
  const prefixSource = name.slice(0, Math.max(0, name.length - suffix.length))
  const prefixBudget = availableWidth - measureText(element, ellipsis) - measureText(element, suffix)

  let start = 0
  let end = prefixSource.length
  while (start < end) {
    const middle = Math.ceil((start + end) / 2)
    if (measureText(element, prefixSource.slice(0, middle)) <= prefixBudget) start = middle
    else end = middle - 1
  }

  const prefix = prefixSource.slice(0, start)
  return `${prefix}${ellipsis}${suffix}` || ellipsis
}

const refreshFileDisplayNames = () => {
  const names = {}
  for (const [index, entry] of fileEntries.value.entries()) {
    const element = fileNameElements.get(entry.entryId)
    names[entry.entryId] = element
      ? getResponsiveFileName(element, entry, hasMoreFileEntries.value && index === fileEntries.value.length - 1)
      : entry.name
  }
  fileDisplayNames.value = names
}

const queueFileDisplayNameRefresh = () => {
  if (fileNameAnimationFrame) return
  fileNameAnimationFrame = window.requestAnimationFrame(() => {
    fileNameAnimationFrame = 0
    refreshFileDisplayNames()
  })
}

const setFileNameElement = (entryId, element) => {
  const previous = fileNameElements.get(entryId)
  if (previous === element) return
  if (previous && previous !== element) fileNameResizeObserver?.unobserve(previous)
  if (!element) {
    fileNameElements.delete(entryId)
    fileNameRefCallbacks.delete(entryId)
    return
  }
  fileNameElements.set(entryId, element)
  fileNameResizeObserver?.observe(element)
  queueFileDisplayNameRefresh()
}

const fileNameElementRef = (entryId) => {
  let callback = fileNameRefCallbacks.get(entryId)
  if (!callback) {
    callback = (element) => setFileNameElement(entryId, element)
    fileNameRefCallbacks.set(entryId, callback)
  }
  return callback
}

const displayedFileName = (entry) => fileDisplayNames.value[entry.entryId] ?? entry.name

const formatBytes = (bytes) => {
  if (!Number.isFinite(bytes) || bytes < 0) return ''
  if (bytes < 1024) return `${bytes} B`
  const value = bytes < 1024 * 1024 ? bytes / 1024 : bytes / (1024 * 1024)
  const unit = bytes < 1024 * 1024 ? 'KB' : 'MB'
  return `${value <= 10 ? value.toFixed(1) : Math.round(value)} ${unit}`
}

const imageDimensions = computed(() => `${props.item.imageWidth ?? 1} × ${props.item.imageHeight ?? 1}`)

const imageSize = computed(() => formatBytes(props.item.imageRawByteSize) || '—')

const imageNeedsMinWidthCrop = computed(() => props.item.mediaKind === 'image' && (props.item.imageAspectRatio ?? 1) * 28 < 30)

const imageNeedsMaxWidthCrop = computed(() => props.item.mediaKind === 'image' &&
  (props.item.imageAspectRatio ?? 1) * 28 > mediaContentWidth.value * 0.48)

const imagePreviewStyle = computed(() => props.item.mediaKind === 'image'
  ? { '--image-natural-width': `${Math.max(30, Math.round((props.item.imageAspectRatio ?? 1) * 28))}px` }
  : {})

const hasMeta = computed(() => Boolean(props.item.createdAt || props.item.format))

const relativeTime = computed(() => formatClipboardRelativeTime(props.item.createdAt))

onMounted(() => {
  if (typeof ResizeObserver === 'undefined') return

  fileNameResizeObserver = new ResizeObserver(queueFileDisplayNameRefresh)
  for (const element of fileNameElements.values()) fileNameResizeObserver.observe(element)
  queueFileDisplayNameRefresh()

  if (!mediaContentRef.value) return
  const updateWidth = () => { mediaContentWidth.value = mediaContentRef.value?.clientWidth ?? 0 }
  mediaResizeObserver = new ResizeObserver(updateWidth)
  mediaResizeObserver.observe(mediaContentRef.value)
  updateWidth()
})

watch(
  () => [props.item.id, props.item.mediaKind, ...fileEntries.value.map((entry) => entry.entryId)],
  loadFileIcons,
  { immediate: true }
)

watch(
  () => [props.item.mediaKind, ...fileEntries.value.map((entry) => `${entry.entryId}:${entry.name}:${entry.extension ?? ''}`)],
  async () => {
    await nextTick()
    queueFileDisplayNameRefresh()
  },
  { immediate: true }
)

onBeforeUnmount(() => {
  fileIconRequest += 1
  releaseFileIcons()
  mediaResizeObserver?.disconnect()
  fileNameResizeObserver?.disconnect()
  if (fileNameAnimationFrame) window.cancelAnimationFrame(fileNameAnimationFrame)
})
</script>
