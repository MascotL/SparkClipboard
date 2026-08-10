<template>
  <section class="main-menu-static-page">
    <p>{{ description }}</p>
  </section>
</template>

<script setup>
defineProps({
  description: { type: String, default: '此页面将以独立交互组件实现。' }
})
</script>
