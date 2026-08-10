<template>
  <div class="window-controls" aria-label="窗口控制">
    <button
      class="window-control-button"
      type="button"
      aria-label="最小化"
      @click="emit('minimize')"
    >
      <Icon :icon="minimizeLine" />
    </button>
    <button
      class="window-control-button is-close"
      type="button"
      aria-label="关闭"
      @click="emit('close')"
    >
      <Icon :icon="closeLine" />
    </button>
  </div>
</template>

<script setup>
import { Icon } from "@iconify/vue";
import closeLine from "@iconify-icons/mingcute/close-line";
import minimizeLine from "@iconify-icons/mingcute/minimize-line";

const emit = defineEmits(["minimize", "close"]);
</script>
