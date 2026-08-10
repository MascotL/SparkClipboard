<template>
  <button
    class="emoji-grid-card"
    :class="{ 'is-symbol': item.kind === 'symbol', 'is-keyboard-selected': selected }"
    :data-character-id="item.id"
    type="button"
    tabindex="-1"
    @click="$emit('select', item)"
  >
    <span v-if="renderCharacter">{{ item.value }}</span>
  </button>
</template>

<script setup>
defineProps({
  item: {
    type: Object,
    required: true
  },
  renderCharacter: {
    type: Boolean,
    default: true
  },
  selected: {
    type: Boolean,
    default: false
  }
})

defineEmits(['select'])
</script>
