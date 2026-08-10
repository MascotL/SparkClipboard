<template>
  <span class="clipboard-format-tag" :data-tone="tone">
    {{ format }}
  </span>
</template>

<script setup>
defineProps({
  format: {
    type: String,
    required: true
  },
  tone: {
    type: String,
    default: 'other'
  }
})
</script>
