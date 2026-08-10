<template>
  <article class="setting-row-card" :data-implemented="implemented">
    <div class="setting-row-main">
      <div class="setting-row-copy">
        <div class="setting-row-title-line">
          <h3>{{ title }}</h3>
          <span v-if="implemented !== undefined" class="setting-row-status">
            {{ implemented ? "已实装" : "未实装" }}
          </span>
        </div>
        <p>{{ description }}</p>
      </div>
    </div>

    <div class="setting-row-control">
      <slot />
    </div>
  </article>
</template>

<script setup>
defineProps({
  title: {
    type: String,
    required: true,
  },
  description: {
    type: String,
    required: true,
  },
  implemented: {
    type: Boolean,
    default: undefined,
  },
});
</script>
