<script setup>
import { computed } from "vue";
import { cn } from "@/lib/utils";
import { useSidebar } from "./context";

const props = defineProps({
  side: { type: String, default: "left" },
  variant: { type: String, default: "sidebar" },
  collapsible: { type: String, default: "offcanvas" },
  class: {
    type: [Boolean, null, String, Object, Array],
    required: false,
    skipCheck: true,
  },
});

const { state } = useSidebar();

const collapsibleState = computed(() => {
  if (props.collapsible === "none" || state.value === "expanded") return "";
  return props.collapsible;
});
</script>

<template>
  <aside
    data-slot="sidebar"
    data-sidebar="sidebar"
    :data-state="state"
    :data-side="side"
    :data-variant="variant"
    :data-collapsible="collapsibleState"
    :class="
      cn(
        'group/sidebar relative flex h-svh shrink-0 flex-col border-sidebar-border bg-sidebar text-sidebar-foreground transition-[width] duration-200 ease-linear',
        collapsible === 'none'
          ? 'w-[var(--sidebar-width)]'
          : state === 'collapsed' && collapsible === 'icon'
            ? 'w-[var(--sidebar-width-icon)]'
            : 'w-[var(--sidebar-width)]',
        side === 'left' ? 'border-r' : 'border-l',
        variant === 'floating' && 'm-2 h-[calc(100svh-1rem)] rounded-lg border shadow-sm',
        props.class,
      )
    "
  >
    <slot />
  </aside>
</template>
