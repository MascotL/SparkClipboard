<template>
  <section class="main-menu-page-view">
    <header class="main-menu-page-header" aria-label="拖拽窗口">
      <h1>{{ title }}</h1>
      <div class="main-menu-page-drag-region" data-tauri-drag-region aria-hidden="true" />
    </header>
    <div class="main-menu-page-body">
      <ScrollArea class="main-menu-page-scroll">
        <div class="main-menu-page-content">
          <slot />
        </div>
      </ScrollArea>
    </div>
  </section>
</template>

<script setup>
import { ScrollArea } from "@/components/ui/scroll-area";

defineProps({
  title: {
    type: String,
    required: true
  }
})

</script>
