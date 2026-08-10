<script setup>
import { cn } from "@/lib/utils";
import { useSidebar } from "./context";

const props = defineProps({
  class: {
    type: [Boolean, null, String, Object, Array],
    required: false,
    skipCheck: true,
  },
});

const { toggleSidebar } = useSidebar();
</script>

<template>
  <button
    data-slot="sidebar-rail"
    data-sidebar="rail"
    aria-label="Toggle Sidebar"
    tabindex="-1"
    title="Toggle Sidebar"
    :class="
      cn(
        'absolute inset-y-0 z-20 hidden w-4 -translate-x-1/2 transition-all ease-linear hover:after:bg-sidebar-border sm:flex',
        'after:absolute after:inset-y-0 after:left-1/2 after:w-[2px]',
        'group-data-[side=left]/sidebar:-right-4 group-data-[side=right]/sidebar:left-0',
        props.class,
      )
    "
    @click="toggleSidebar"
  />
</template>
