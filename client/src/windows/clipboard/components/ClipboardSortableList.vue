<template>
  <div class="clipboard-sortable-list" :class="{ 'is-locked': locked }" v-bind="$attrs" @wheel.capture="handleWheel">
    <ScrollArea ref="scrollAreaRef" class="clipboard-scroll-area">
      <div
        class="clipboard-virtual-spacer"
        :class="{ 'is-dragging': dragState.active }"
        :style="{ height: `${virtualTotalHeight}px` }"
      >
        <template v-for="row in virtualItems" :key="row.key">
          <div
            v-if="row.type === 'placeholder'"
            class="clipboard-drag-placeholder"
            :style="{ transform: `translateY(${row.offset}px)` }"
          />
          <slot
            v-else
            name="item"
            :item="row.item"
            :offset="row.offset"
            :muted="dragState.active && row.group !== dragState.group"
            :dragging="dragState.active && row.id === dragState.item?.id"
            :hasDividerBefore="row.visualIndex > 0"
            :searchEnterOffset="getSearchEnterOffset(row)"
            :dragEvents="createDragEvents(row)"
          />
        </template>
        <div ref="loadMoreSentinelRef" class="clipboard-load-more-sentinel" aria-hidden="true" />
      </div>
    </ScrollArea>

    <Transition name="clipboard-scroll-top">
      <button
        v-if="showScrollToTop"
        type="button"
        class="clipboard-scroll-top-button"
        aria-label="回到顶部"
        title="回到顶部"
        @click.stop="scrollToTop"
      >
        <Icon :icon="toTopIcon" />
      </button>
    </Transition>

    <div
      v-if="dragState.active && dragState.item"
      ref="dragPreviewRef"
      class="clipboard-drag-preview"
      :style="{
        width: `${dragState.rect.width}px`
      }"
    >
      <slot name="preview" :item="dragState.item" />
    </div>
  </div>
</template>

<script setup>
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { Icon } from '@iconify/vue'
import { useVirtualizer } from '@tanstack/vue-virtual'
import { ScrollArea } from '@/components/ui/scroll-area'
import toTopIcon from '@iconify-icons/icon-park/to-top'

defineOptions({
  inheritAttrs: false
})

const props = defineProps({
  items: {
    type: Array,
    required: true
  },
  itemHeight: {
    type: Number,
    default: 44
  },
  overscan: {
    type: Number,
    default: 6
  },
  autoScrollEdge: {
    type: Number,
    default: 24
  },
  autoScrollSpeed: {
    type: Number,
    default: 7
  },
  draggable: {
    type: Boolean,
    default: true
  },
  locked: {
    type: Boolean,
    default: false
  },
  searchEnterIds: {
    type: Array,
    default: () => []
  },
  hasMore: {
    type: Boolean,
    default: false
  },
  loading: {
    type: Boolean,
    default: false
  }
})

const emit = defineEmits(['reorder', 'scroll', 'rendered-items', 'load-more'])

const scrollAreaRef = ref(null)
const viewportRef = ref(null)
const dragPreviewRef = ref(null)
const loadMoreSentinelRef = ref(null)
let resizeObserver
let loadMoreObserver
let autoScrollFrame = 0
let dragFrame = 0
let scrollFrame = 0
let latestPointerY = 0
let nearBottom = false

// TanStack Virtual owns all scroll geometry. The 4px visual contract is
// expressed as library options instead of hand-written slot math:
// - PADDING_START/PADDING_END: top/bottom list whitespace
// - GAP: spacing between rows (card visual height = itemHeight - GAP)
// - scrollPaddingStart/scrollPaddingEnd: 4px reveal margin above/below the
//   keyboard-selected item
const PADDING_START = 4
const PADDING_END = 4
const GAP = 4

const virtualizer = useVirtualizer(computed(() => ({
  count: props.items.length,
  getScrollElement: () => viewportRef.value,
  estimateSize: () => props.itemHeight,
  gap: GAP,
  paddingStart: PADDING_START,
  paddingEnd: PADDING_END,
  scrollPaddingStart: GAP,
  scrollPaddingEnd: GAP,
  overscan: props.overscan,
  getItemKey: (index) => props.items[index]?.id ?? index,
  scrollToFn: (offset, { behavior }) => {
    const element = viewportRef.value
    if (!element) return
    if (behavior === 'smooth') {
      element.scrollTo({ top: offset, behavior: 'smooth' })
    } else {
      element.scrollTop = offset
    }
  }
})))

// 分页预取：无论鼠标滚动还是键盘滚动（scrollToIndex 都会触发 scroll 事件），
// 只要靠近底部约 LOAD_MORE_PREFETCH_ROWS 行，就请求下一页；离开底部后重置。
const checkNearBottomLoadMore = () => {
  const scrollTop = viewportRef.value?.scrollTop ?? 0
  const totalHeight = virtualizer.value.getTotalSize()
  const viewportHeight = viewportRef.value?.clientHeight ?? 0
  const rowHeight = props.itemHeight + GAP
  const prefetchDistance = rowHeight * 8
  const isNearBottom = totalHeight - (scrollTop + viewportHeight) <= prefetchDistance
  if (isNearBottom && !nearBottom) {
    nearBottom = true
    if (props.hasMore && !props.loading) {
      emit('load-more')
    }
  } else if (!isNearBottom) {
    nearBottom = false
  }
}

const observeLoadMoreSentinel = () => {
  loadMoreObserver?.disconnect()
  if (!viewportRef.value || !loadMoreSentinelRef.value || typeof IntersectionObserver === 'undefined') return

  loadMoreObserver = new IntersectionObserver(([entry]) => {
    if (entry?.isIntersecting && props.hasMore && !props.loading) emit('load-more')
  }, {
    root: viewportRef.value,
    // 提前一小段预取，避免用户碰到底部才看到加载空档。
    rootMargin: '0px 0px 160px 0px',
    threshold: 0
  })
  loadMoreObserver.observe(loadMoreSentinelRef.value)
}

const dragState = reactive({
  active: false,
  pending: false,
  pointerId: null,
  group: '',
  sourceIndex: -1,
  targetIndex: -1,
  startPointerY: 0,
  grabOffsetY: 0,
  rect: {
    left: 0,
    top: 0,
    width: 0,
    height: 0
  },
  item: null
})

const groupedItems = computed(() => {
  const pinned = []
  const normal = []

  props.items.forEach((item) => {
    ;(item.pinned ? pinned : normal).push(item)
  })

  return { pinned, normal }
})

const groupBounds = computed(() => {
  const pinnedCount = groupedItems.value.pinned.length
  const normalCount = groupedItems.value.normal.length

  return {
    pinned: {
      start: 0,
      count: pinnedCount,
      end: pinnedCount
    },
    normal: {
      start: pinnedCount,
      count: normalCount,
      end: pinnedCount + normalCount
    }
  }
})

const displayRows = computed(() => [
  ...groupedItems.value.pinned.map((item) => ({ id: item.id, item, group: 'pinned' })),
  ...groupedItems.value.normal.map((item) => ({ id: item.id, item, group: 'normal' }))
].map((row, index) => ({ ...row, index })))

// Visual layout during drag. The virtualizer keeps measuring the original
// index space; only the rendered order/offsets shift until the drop commits.
const layoutRows = computed(() => {
  const rows = displayRows.value
  if (!dragState.active || !dragState.item) {
    return rows.map((row, index) => ({ ...row, visualIndex: index }))
  }

  const bounds = groupBounds.value[dragState.group]
  const sourcePosition = bounds.start + dragState.sourceIndex
  const targetPosition = bounds.start + dragState.targetIndex
  const visualIndex = (index) => {
    if (rows[index]?.group !== dragState.group || rows[index]?.id === dragState.item?.id) return index
    if (targetPosition > sourcePosition && index > sourcePosition && index <= targetPosition) return index - 1
    if (targetPosition < sourcePosition && index >= targetPosition && index < sourcePosition) return index + 1
    return index
  }
  return rows.map((row, index) => ({ ...row, visualIndex: visualIndex(index) }))
})

const virtualTotalHeight = computed(() => virtualizer.value.getTotalSize())

const virtualItems = computed(() => virtualizer.value.getVirtualItems().map((item) => {
  const row = layoutRows.value[item.index]
  if (!row) return null
  if (dragState.active && dragState.item && row.id === dragState.item.id) {
    const bounds = groupBounds.value[dragState.group]
    const placeholderOffset = PADDING_START + (bounds.start + dragState.targetIndex) * (props.itemHeight + GAP)
    return { ...row, type: 'placeholder', offset: placeholderOffset, key: `placeholder-${row.id}` }
  }
  return { ...row, type: 'item', offset: PADDING_START + row.visualIndex * (props.itemHeight + GAP), key: item.key }
}).filter(Boolean))

const showScrollToTop = computed(() => virtualizer.value.scrollOffset > props.itemHeight)

const getSearchEnterOffset = (row) => {
  if (!props.searchEnterIds.includes(row.id)) {
    return 0
  }
  const scrollTop = virtualizer.value.scrollOffset ?? 0
  const viewportHeight = viewportRef.value?.clientHeight ?? 0
  const rowHeight = props.itemHeight + GAP
  return Math.max(rowHeight, viewportHeight - (row.offset - scrollTop) + rowHeight)
}

watch(virtualItems, (rows) => {
  emit('rendered-items', rows.filter((row) => row.type === 'item').map((row) => row.id))
}, { immediate: true })

// 不依赖手动绑定的 scroll 事件：TanStack 虚拟器每次滚动都会更新 scrollOffset，
// 监听它即可覆盖鼠标滚动、键盘滚动与程序化滚动三种路径。
watch(() => virtualizer.value.scrollOffset, () => {
  checkNearBottomLoadMore()
})

const getDragPreviewTop = (pointerY = latestPointerY) => {
  const viewportRect = viewportRef.value?.getBoundingClientRect()
  const min = viewportRect?.top ?? 0
  const max = viewportRect ? viewportRect.bottom - dragState.rect.height : window.innerHeight - dragState.rect.height

  return Math.min(max, Math.max(min, pointerY - dragState.grabOffsetY))
}

const updateDragPreview = () => {
  if (!dragPreviewRef.value) {
    return
  }

  dragPreviewRef.value.style.transform = `translate3d(${dragState.rect.left}px, ${getDragPreviewTop()}px, 0)`
}

const handleScroll = () => {
  const scrollTop = viewportRef.value?.scrollTop ?? 0
  checkNearBottomLoadMore()
  if (scrollFrame) {
    return
  }
  scrollFrame = window.requestAnimationFrame(() => {
    scrollFrame = 0
    emit('scroll', scrollTop)
  })
}

const bindViewport = () => {
  viewportRef.value = scrollAreaRef.value?.$el?.querySelector('[data-slot="scroll-area-viewport"]') ?? null
  viewportRef.value?.addEventListener('scroll', handleScroll, { passive: true })
  if (viewportRef.value && resizeObserver) {
    resizeObserver.observe(viewportRef.value)
  }
  observeLoadMoreSentinel()
}

const getGroupItems = (group) => groupedItems.value[group] ?? []

const updateTargetIndex = () => {
  if (!dragState.active || !viewportRef.value) {
    return
  }

  const bounds = groupBounds.value[dragState.group]
  const viewportRect = viewportRef.value.getBoundingClientRect()
  const scrollTop = viewportRef.value.scrollTop
  const localY = latestPointerY - viewportRect.top + scrollTop
  const rowHeight = props.itemHeight + GAP
  const groupTop = PADDING_START + bounds.start * rowHeight
  const groupBottom = PADDING_START + bounds.end * rowHeight
  const clampedY = Math.min(groupBottom - 1, Math.max(groupTop, localY))
  const nextIndex = Math.min(bounds.count - 1, Math.max(0, Math.floor((clampedY - groupTop) / rowHeight)))

  if (nextIndex !== dragState.targetIndex) {
    dragState.targetIndex = nextIndex
  }
}

const stopAutoScroll = () => {
  if (autoScrollFrame) {
    window.cancelAnimationFrame(autoScrollFrame)
    autoScrollFrame = 0
  }
}

const stopDragFrame = () => {
  if (dragFrame) {
    window.cancelAnimationFrame(dragFrame)
    dragFrame = 0
  }
}

const stopScrollFrame = () => {
  if (scrollFrame) {
    window.cancelAnimationFrame(scrollFrame)
    scrollFrame = 0
  }
}

const requestDragFrame = () => {
  if (dragFrame) {
    return
  }
  dragFrame = window.requestAnimationFrame(() => {
    dragFrame = 0
    updateDragPreview()
    updateTargetIndex()
  })
}

const runAutoScroll = () => {
  stopAutoScroll()

  const tick = () => {
    if (!dragState.active || !viewportRef.value) {
      stopAutoScroll()
      return
    }

    const viewportRect = viewportRef.value.getBoundingClientRect()
    const maxScroll = Math.max(0, virtualTotalHeight.value - viewportRef.value.clientHeight)
    let delta = 0

    if (latestPointerY < viewportRect.top + props.autoScrollEdge) {
      delta = -props.autoScrollSpeed
    } else if (latestPointerY > viewportRect.bottom - props.autoScrollEdge) {
      delta = props.autoScrollSpeed
    }

    if (delta !== 0) {
      viewportRef.value.scrollTop = Math.min(maxScroll, Math.max(0, viewportRef.value.scrollTop + delta))
      requestDragFrame()
    }

    autoScrollFrame = window.requestAnimationFrame(tick)
  }

  autoScrollFrame = window.requestAnimationFrame(tick)
}

const endDrag = () => {
  if (!dragState.active && !dragState.pending) {
    return
  }

  const item = dragState.item
  const fromIndex = dragState.sourceIndex
  const toIndex = dragState.targetIndex
  const group = dragState.group

  dragState.active = false
  dragState.pending = false
  dragState.pointerId = null
  dragState.item = null
  stopAutoScroll()
  stopDragFrame()

  if (item && fromIndex !== toIndex) {
    emit('reorder', { group, item, fromIndex, toIndex })
  }
}

const handlePointerMove = (event) => {
  if ((!dragState.active && !dragState.pending) || event.pointerId !== dragState.pointerId) {
    return
  }

  latestPointerY = event.clientY

  if (dragState.pending && Math.abs(event.clientY - dragState.startPointerY) < 4) {
    return
  }

  event.preventDefault()

  if (dragState.pending) {
    dragState.pending = false
    dragState.active = true
    nextTick(updateDragPreview)
    runAutoScroll()
  }

  requestDragFrame()
}

const handleWheel = (event) => {
  if (props.locked) {
    event.preventDefault()
  }
}

const scrollToTop = () => {
  virtualizer.value.scrollToOffset(0, { behavior: 'smooth' })
}

const handlePointerUp = (event) => {
  if (event.pointerId === dragState.pointerId) {
    endDrag()
  }
}

const startDrag = (event, item) => {
  if (props.locked || !props.draggable || event.button !== 0 || !item.id) {
    return
  }

  const sourceGroupItems = getGroupItems(item.group)
  const sourceIndex = sourceGroupItems.findIndex((entry) => entry.id === item.id)

  if (sourceIndex < 0) {
    return
  }

  const rect = event.currentTarget.getBoundingClientRect()
  dragState.active = false
  dragState.pending = true
  dragState.pointerId = event.pointerId
  dragState.group = item.group
  dragState.sourceIndex = sourceIndex
  dragState.targetIndex = sourceIndex
  latestPointerY = event.clientY
  dragState.startPointerY = event.clientY
  dragState.grabOffsetY = event.clientY - rect.top
  dragState.rect = {
    left: rect.left,
    top: rect.top,
    width: rect.width,
    height: rect.height
  }
  dragState.item = item.item
  event.currentTarget.setPointerCapture?.(event.pointerId)
  updateTargetIndex()
}

const createDragEvents = (item) => ({
  pointerdown: (event) => startDrag(event, item)
})

watch(() => props.items, () => {
  nextTick(() => {
    bindViewport()
    observeLoadMoreSentinel()
  })
})

onMounted(async () => {
  await nextTick()
  resizeObserver = new ResizeObserver(() => {
    virtualizer.value.measure()
  })
  bindViewport()
  window.addEventListener('pointermove', handlePointerMove)
  window.addEventListener('pointerup', handlePointerUp)
  window.addEventListener('pointercancel', handlePointerUp)
})

onBeforeUnmount(() => {
  loadMoreObserver?.disconnect()
  viewportRef.value?.removeEventListener('scroll', handleScroll)
  resizeObserver?.disconnect()
  window.removeEventListener('pointermove', handlePointerMove)
  window.removeEventListener('pointerup', handlePointerUp)
  window.removeEventListener('pointercancel', handlePointerUp)
  stopAutoScroll()
  stopDragFrame()
  stopScrollFrame()
})

defineExpose({
  bindViewport,
  scrollToTop() {
    virtualizer.value.scrollToOffset(0, { behavior: 'auto' })
  },
  scrollToIndex(index, profile = 'single') {
    if (index < 0 || index >= props.items.length) return
    // Long-press repeat uses instant snap so rapid key repeats never queue up;
    // single presses keep the smooth reveal so the 4px landing is visible.
    virtualizer.value.scrollToIndex(index, {
      align: 'auto',
      behavior: profile === 'repeat' ? 'auto' : 'smooth'
    })
    // 键盘滚动同样参与分页预取：滚动落点后立即检查是否已接近底部。
    checkNearBottomLoadMore()
  }
})
</script>
