<template>
  <component
    :is="as"
    ref="lineEl"
    class="emoji-tooltip-line"
    :class="{ 'is-marquee': overflowing }"
  >
    <span ref="trackEl" class="emoji-tooltip-track">
      <span>{{ text }}</span>
      <span v-if="overflowing" aria-hidden="true">{{ text }}</span>
    </span>
  </component>
</template>

<script setup>
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'

const props = defineProps({
  as: {
    type: String,
    default: 'span'
  },
  text: {
    type: String,
    default: ''
  }
})

const lineEl = ref(null)
const trackEl = ref(null)
const overflowing = ref(false)
let resizeObserver

const updateOverflow = async () => {
  overflowing.value = false
  await nextTick()

  const line = lineEl.value
  const track = trackEl.value
  overflowing.value = Boolean(line && track && track.scrollWidth > line.clientWidth + 1)
}

watch(() => props.text, updateOverflow, { immediate: true })

onMounted(() => {
  resizeObserver = new ResizeObserver(updateOverflow)
  if (lineEl.value) {
    resizeObserver.observe(lineEl.value)
  }
})

onBeforeUnmount(() => {
  resizeObserver?.disconnect()
})
</script>
