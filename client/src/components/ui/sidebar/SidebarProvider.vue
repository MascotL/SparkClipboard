<script setup>
import { computed, onMounted, onUnmounted, provide, ref, watch } from "vue";
import { cn } from "@/lib/utils";
import {
  SIDEBAR_CONTEXT,
  SIDEBAR_KEYBOARD_SHORTCUT,
  SIDEBAR_WIDTH,
  SIDEBAR_WIDTH_ICON,
  SIDEBAR_WIDTH_MOBILE,
} from "./context";

const props = defineProps({
  defaultOpen: { type: Boolean, default: true },
  open: { type: Boolean, default: undefined },
  storageKey: { type: String, default: "sidebar" },
  class: {
    type: [Boolean, null, String, Object, Array],
    required: false,
    skipCheck: true,
  },
});

const emit = defineEmits(["update:open"]);

const localOpen = ref(props.defaultOpen);
const openMobile = ref(false);
const isMobile = ref(false);

const open = computed(() => props.open ?? localOpen.value);
const state = computed(() => (open.value ? "expanded" : "collapsed"));

function persistOpen(value) {
  if (!props.storageKey || typeof localStorage === "undefined") return;
  localStorage.setItem(props.storageKey, String(value));
}

function setOpen(value) {
  if (props.open === undefined) localOpen.value = value;
  emit("update:open", value);
  persistOpen(value);
}

function setOpenMobile(value) {
  openMobile.value = value;
}

function toggleSidebar() {
  if (isMobile.value) {
    openMobile.value = !openMobile.value;
    return;
  }

  setOpen(!open.value);
}

function updateIsMobile() {
  isMobile.value = window.matchMedia("(max-width: 767px)").matches;
}

function handleKeydown(event) {
  if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === SIDEBAR_KEYBOARD_SHORTCUT) {
    event.preventDefault();
    toggleSidebar();
  }
}

onMounted(() => {
  if (props.storageKey) {
    const storedOpen = localStorage.getItem(props.storageKey);
    if (storedOpen !== null && props.open === undefined) {
      localOpen.value = storedOpen === "true";
    }
  }

  updateIsMobile();
  window.addEventListener("resize", updateIsMobile);
  window.addEventListener("keydown", handleKeydown);
});

onUnmounted(() => {
  window.removeEventListener("resize", updateIsMobile);
  window.removeEventListener("keydown", handleKeydown);
});

watch(
  () => props.open,
  (value) => {
    if (value !== undefined) persistOpen(value);
  },
);

provide(SIDEBAR_CONTEXT, {
  state,
  open,
  setOpen,
  openMobile,
  setOpenMobile,
  isMobile,
  toggleSidebar,
});
</script>

<template>
  <div
    data-slot="sidebar-wrapper"
    class="group/sidebar-wrapper flex min-h-svh w-full bg-background text-foreground"
    :data-state="state"
    :style="{
      '--sidebar-width': SIDEBAR_WIDTH,
      '--sidebar-width-mobile': SIDEBAR_WIDTH_MOBILE,
      '--sidebar-width-icon': SIDEBAR_WIDTH_ICON,
    }"
    :class="cn(props.class)"
  >
    <slot />
  </div>
</template>
