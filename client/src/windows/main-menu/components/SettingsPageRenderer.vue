<template>
  <SettingsSection v-for="section in page.sections" :key="section.id" :title="section.title" :description="section.description">
    <SettingRowCard
      v-for="field in section.fields"
      :key="field.key"
      :title="field.label"
      :description="field.description"
    >
      <Switch
        v-if="field.control === 'switch'"
        :model-value="valueOf(field)"
        :aria-label="field.label"
        @update:model-value="updateValue(field, $event)"
      />

      <div v-else-if="field.control === 'number'" class="setting-number-control">
        <Input
          :model-value="valueOf(field)"
          type="number"
          :min="field.min"
          :max="field.max"
          :step="field.step"
          class="setting-number-input"
          :aria-label="field.label"
          @update:model-value="updateNumber(field, $event)"
        />
        <input
          v-if="field.range"
          :value="valueOf(field)"
          class="setting-range-input"
          type="range"
          :min="field.min"
          :max="field.max"
          :step="field.step"
          :aria-label="field.label"
          @input="updateNumber(field, $event.target.value)"
        >
      </div>

      <Select
        v-else-if="field.control === 'select'"
        :model-value="valueOf(field)"
        @update:model-value="updateValue(field, $event)"
      >
        <SelectTrigger class="setting-select-trigger" :aria-label="field.label">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          <SelectItem v-for="item in field.options" :key="item.value" :value="item.value">
            {{ item.label }}
          </SelectItem>
        </SelectContent>
      </Select>
    </SettingRowCard>
  </SettingsSection>
</template>

<script setup>
import { Input } from '@/components/ui/input'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue
} from '@/components/ui/select'
import { Switch } from '@/components/ui/switch'
import { getSettingValue, setSettingValue } from '../settings/config-store.js'
import SettingRowCard from './SettingRowCard.vue'
import SettingsSection from './SettingsSection.vue'

defineProps({
  page: { type: Object, required: true }
})

const valueOf = (field) => getSettingValue(field.key)

const updateValue = (field, value) => setSettingValue(field.key, value)

const updateNumber = (field, value) => {
  const parsed = Number(value)
  if (!Number.isFinite(parsed)) return
  const minimum = Number.isFinite(field.min) ? field.min : Number.NEGATIVE_INFINITY
  const maximum = Number.isFinite(field.max) ? field.max : Number.POSITIVE_INFINITY
  setSettingValue(field.key, Math.min(maximum, Math.max(minimum, parsed)))
}
</script>
