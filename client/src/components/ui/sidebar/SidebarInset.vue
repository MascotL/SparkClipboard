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
  <main
    data-slot="sidebar-inset"
    :class="cn('relative flex min-h-svh flex-1 flex-col bg-background', props.class)"
  >
    <slot />
  </main>
</template>
