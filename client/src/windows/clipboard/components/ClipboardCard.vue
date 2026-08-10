<template>
  <article
    class="clipboard-context-item"
    :class="{ 'is-search-entering': isSearchEntering }"
    :data-pinned="item.pinned ? 'true' : undefined"
    :data-muted="muted ? 'true' : undefined"
    :data-dragging="dragging ? 'true' : undefined"
    :data-context-selected="contextSelected ? 'true' : undefined"
    :data-multi-selected="multiSelected ? 'true' : undefined"
    :data-keyboard-selected="keyboardSelected ? 'true' : undefined"
    :data-divider-before="hasDividerBefore ? 'true' : undefined"
    role="button"
    tabindex="-1"
    :style="cardStyle"
    @click="emit('select', item)"
    @contextmenu="emit('context-menu', $event, item)"
    @pointermove="emit('activate', item)"
  >
    <ClipboardItemBody :item="item" />
  </article>
</template>

<script setup>
import { computed, onMounted, ref } from 'vue'
import ClipboardItemBody from './ClipboardItemBody.vue'

const props = defineProps({
  item: {
    type: Object,
    required: true
  },
  offset: {
    type: Number,
    default: null
  },
  muted: {
    type: Boolean,
    default: false
  },
  dragging: {
    type: Boolean,
    default: false
  },
  contextSelected: {
    type: Boolean,
    default: false
  },
  multiSelected: {
    type: Boolean,
    default: false
  },
  keyboardSelected: {
    type: Boolean,
    default: false
  },
  hasDividerBefore: {
    type: Boolean,
    default: false
  },
  searchEnterOffset: {
    type: Number,
    default: 0
  }
})

const emit = defineEmits(['select', 'context-menu', 'activate'])

const cardStyle = computed(() => (
  {
    ...(Number.isFinite(props.offset) ? { transform: `translateY(${props.offset}px)` } : {}),
    '--search-enter-offset': `${props.searchEnterOffset}px`
  }
))

const isSearchEntering = ref(false)

onMounted(() => {
  if (props.searchEnterOffset > 0) {
    isSearchEntering.value = true
    window.requestAnimationFrame(() => {
      isSearchEntering.value = false
    })
  }
})

</script>
