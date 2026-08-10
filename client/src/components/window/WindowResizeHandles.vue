<template>
  <span
    v-for="handle in handles"
    :key="handle.className"
    class="window-resize-handle"
    :class="[`is-${handle.className}`, `window-resize-handle--${variant}`]"
    @pointerdown.left.stop.prevent="startResize(handle.direction)"
  />
</template>

<script setup>
import { desktopCommunication } from '@/communication/desktop'

const { variant = 'main' } = defineProps({
  variant: {
    type: String,
    default: 'main'
  }
})

const handles = [
  { className: 'north', direction: 'North' }, { className: 'south', direction: 'South' },
  { className: 'east', direction: 'East' }, { className: 'west', direction: 'West' },
  { className: 'north-east', direction: 'NorthEast' }, { className: 'north-west', direction: 'NorthWest' },
  { className: 'south-east', direction: 'SouthEast' }, { className: 'south-west', direction: 'SouthWest' }
]

const startResize = async (direction) => {
  try {
    await desktopCommunication.window.startResizeDragging(direction)
  } catch {
    // The standalone Vite preview has no native window host.
  }
}
</script>
