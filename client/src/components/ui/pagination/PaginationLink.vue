<script setup>
import { PaginationListItem, useForwardProps } from "reka-ui";
import { cn } from "@/lib/utils";
import { buttonVariants } from "@/components/ui/button";

const props = defineProps({
  value: { type: Number, required: true },
  isActive: { type: Boolean, required: false },
  size: { type: String, required: false, default: "icon" },
  asChild: { type: Boolean, required: false },
  as: { type: null, required: false, default: "button" },
  class: {
    type: [Boolean, null, String, Object, Array],
    required: false,
    skipCheck: true,
  },
});

const forwardedProps = useForwardProps(props);
</script>

<template>
  <PaginationListItem
    data-slot="pagination-link"
    v-bind="forwardedProps"
    :class="cn(buttonVariants({ variant: isActive ? 'default' : 'outline', size }), props.class)"
  >
    <slot />
  </PaginationListItem>
</template>
