<template>
  <main class="window-shell" :class="compact ? 'window-shell--compact' : ''">
    <header class="window-header">
      <p v-if="kicker" class="window-kicker">{{ kicker }}</p>
      <h1>{{ title }}</h1>
      <p v-if="description" class="window-description">{{ description }}</p>
    </header>

    <section class="window-content">
      <slot />
    </section>
  </main>
</template>

<script setup>
defineProps({
  compact: {
    type: Boolean,
    default: false
  },
  description: {
    type: String,
    default: ''
  },
  kicker: {
    type: String,
    default: ''
  },
  title: {
    type: String,
    required: true
  }
})
</script>
