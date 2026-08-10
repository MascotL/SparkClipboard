<template>
  <div class="window-frame">
    <div class="window-surface">
      <div class="window-surface-content">
        <slot />
      </div>
      <WindowResizeHandles />
      <WindowControls
        v-if="controls"
        @minimize="emit('minimize')"
        @close="emit('close')"
      />
    </div>
  </div>
</template>

<script setup>
import WindowControls from "./WindowControls.vue";
import WindowResizeHandles from "./WindowResizeHandles.vue";

defineProps({
  controls: {
    type: Boolean,
    default: true
  }
});

const emit = defineEmits(["minimize", "close"]);
</script>
