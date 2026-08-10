<script setup>
import { Primitive } from "reka-ui";
import { cn } from "@/lib/utils";

const props = defineProps({
  asChild: { type: Boolean, required: false },
  as: { type: null, required: false, default: "div" },
  class: {
    type: [Boolean, null, String, Object, Array],
    required: false,
    skipCheck: true,
  },
});
</script>

<template>
  <Primitive
    data-slot="sidebar-group"
    data-sidebar="group"
    :as="as"
    :as-child="asChild"
    :class="cn('relative flex w-full min-w-0 flex-col p-1', props.class)"
  >
    <slot />
  </Primitive>
</template>
