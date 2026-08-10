<script setup>
import { cn } from "@/lib/utils";

const props = defineProps({
  class: {
    type: [Boolean, null, String, Object, Array],
    required: false,
    skipCheck: true,
  },
});
</script>

<template>
  <div
    data-slot="sidebar-separator"
    data-sidebar="separator"
    :class="cn('mx-2 h-px bg-sidebar-border', props.class)"
  />
</template>
