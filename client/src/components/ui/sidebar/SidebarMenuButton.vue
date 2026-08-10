<script setup>
import { Primitive } from "reka-ui";
import { cn } from "@/lib/utils";

const props = defineProps({
  isActive: { type: Boolean, default: false },
  tooltip: { type: String, default: "" },
  size: { type: String, default: "default" },
  class: {
    type: [Boolean, null, String, Object, Array],
    required: false,
    skipCheck: true,
  },
  asChild: { type: Boolean, required: false },
  as: { type: null, required: false, default: "button" },
});
</script>

<template>
  <Primitive
    data-slot="sidebar-menu-button"
    data-sidebar="menu-button"
    :data-active="isActive ? 'true' : undefined"
    :data-size="size"
    :as="as"
    :as-child="asChild"
    :class="
      cn(
        'peer/menu-button flex w-full items-center gap-2 overflow-hidden rounded-md px-2 text-left text-sm outline-none transition-[background,color,width,height,padding] hover:bg-sidebar-accent hover:text-sidebar-accent-foreground focus-visible:ring-2 focus-visible:ring-sidebar-ring active:bg-sidebar-accent data-[active=true]:bg-sidebar-accent data-[active=true]:font-medium data-[active=true]:text-sidebar-accent-foreground disabled:pointer-events-none disabled:opacity-50 [&>svg]:size-4 [&>svg]:shrink-0',
        size === 'sm' && 'h-7 text-xs',
        size === 'default' && 'h-8',
        size === 'lg' && 'h-12 text-sm',
        'group-data-[collapsible=icon]/sidebar:size-8 group-data-[collapsible=icon]/sidebar:p-2 group-data-[collapsible=icon]/sidebar:[&>span]:sr-only',
        props.class,
      )
    "
  >
    <slot />
  </Primitive>
</template>
