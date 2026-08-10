<script setup>
import { computed } from "vue";
import { cn } from "@/lib/utils";

const props = defineProps({
  showIcon: { type: Boolean, default: false },
  class: {
    type: [Boolean, null, String, Object, Array],
    required: false,
    skipCheck: true,
  },
});

const width = computed(() => `${Math.floor(Math.random() * 40) + 50}%`);
</script>

<template>
  <div
    data-slot="sidebar-menu-skeleton"
    data-sidebar="menu-skeleton"
    :class="cn('flex h-8 items-center gap-2 rounded-md px-2', props.class)"
  >
    <div v-if="showIcon" class="size-4 shrink-0 rounded-md bg-sidebar-accent" />
    <div
      class="h-4 max-w-[var(--skeleton-width)] flex-1 rounded-md bg-sidebar-accent"
      :style="{ '--skeleton-width': width }"
    />
  </div>
</template>
