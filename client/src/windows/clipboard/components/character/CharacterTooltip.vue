<template>
  <div
    v-if="state.visible && state.item"
    ref="tooltipEl"
    class="emoji-detail-tooltip"
    :class="`is-${state.placement}`"
    :style="{
      left: `${state.x}px`,
      top: `${state.y}px`,
      maxWidth: `${state.maxWidth}px`
    }"
  >
    <span class="emoji-tooltip-preview" :class="{ 'is-symbol': state.item.kind === 'symbol' }">
      {{ state.item.value }}
      <svg
        v-if="state.item.width === 'fullwidth' || state.item.width === 'halfwidth'"
        class="emoji-tooltip-width-icon"
        :class="`is-${state.item.width}`"
        viewBox="0 0 24 24"
        aria-hidden="true"
      >
        <circle v-if="state.item.width === 'fullwidth'" cx="12" cy="12" r="7" />
        <path
          v-else
          d="M17.5 4.5A8.5 8.5 0 1 0 20 17.2A7.5 7.5 0 0 1 17.5 4.5Z"
        />
      </svg>
    </span>
    <span class="emoji-tooltip-copy">
      <OverflowMarqueeText as="strong" :text="displayLabel" />
      <OverflowMarqueeText as="small" :text="state.item.codepoint" />
    </span>
  </div>
</template>

<script setup>
import { computed, nextTick, reactive, ref, watch } from 'vue'
import OverflowMarqueeText from './OverflowMarqueeText.vue'
import { clipboardTooltipCoordinator } from '@/lib/tooltip-coordinator'

const props = defineProps({
  boundaryEl: {
    type: Object,
    default: null
  }
})

const tooltipEl = ref(null)
const state = reactive({
  visible: false,
  x: 0,
  y: 0,
  maxWidth: 180,
  placement: 'bottom',
  item: null
})

const displayLabel = computed(() => {
  if (!state.item) {
    return ''
  }

  const widthLabel = state.item.width === 'fullwidth'
    ? '全'
    : state.item.width === 'halfwidth'
      ? '半'
      : ''

  return widthLabel ? `${state.item.label} (${widthLabel})` : state.item.label
})

const position = async (event) => {
  const gap = 8
  const bottomPlacementThreshold = 70
  const viewportRect = props.boundaryEl?.getBoundingClientRect?.()
  const triggerY = event.currentTarget?.getBoundingClientRect?.().top ?? event.clientY

  if (!viewportRect) {
    return
  }

  state.maxWidth = Math.max(96, viewportRect.width - gap * 2)
  state.placement = triggerY > viewportRect.bottom - bottomPlacementThreshold ? 'top' : 'bottom'
  state.x = viewportRect.left + gap
  state.y = state.placement === 'top' ? viewportRect.top + gap : viewportRect.bottom - 44

  await nextTick()

  const tooltipRect = tooltipEl.value?.getBoundingClientRect()
  const tooltipWidth = tooltipRect?.width ?? 0
  const tooltipHeight = tooltipRect?.height ?? 0

  state.x = Math.max(viewportRect.left + gap, viewportRect.right - tooltipWidth - gap)
  state.y = state.placement === 'top'
    ? viewportRect.top + gap
    : Math.max(viewportRect.top + gap, viewportRect.bottom - tooltipHeight - gap)
}

const show = (event, item) => {
  clipboardTooltipCoordinator.open('emoji-detail')
  state.item = item
  state.visible = true
  position(event)
}

const hide = () => {
  state.visible = false
  state.item = null
  clipboardTooltipCoordinator.close('emoji-detail')
}

watch(() => clipboardTooltipCoordinator.activeId.value, (id) => {
  if (id !== 'emoji-detail' && state.visible) {
    state.visible = false
    state.item = null
  }
})

defineExpose({
  show,
  hide
})
</script>
