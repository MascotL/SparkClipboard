<template>
  <Popover v-model:open="open">
    <PopoverTrigger as-child>
      <Button
        variant="outline"
        size="sm"
        class="date-range-picker-trigger justify-start text-left font-normal"
        type="button"
      >
        <Icon :icon="calendarLine" />
        {{ label }}
      </Button>
    </PopoverTrigger>

    <PopoverContent class="w-auto p-0" align="start">
      <RangeCalendar
        :model-value="value"
        locale="zh-CN"
        :number-of-months="1"
        initial-focus
        @update:model-value="handleValueChange"
      />
    </PopoverContent>
  </Popover>
</template>

<script setup>
import { computed, ref } from "vue";
import { Icon } from "@iconify/vue";
import { Button } from "@/components/ui/button";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { RangeCalendar } from "@/components/ui/range-calendar";
import calendarLine from "@iconify-icons/mingcute/calendar-line";

const props = defineProps({
  modelValue: {
    type: Object,
    required: true
  }
});

const emit = defineEmits(["update:modelValue"]);
const open = ref(false);

const value = computed({
  get: () => props.modelValue,
  set: (nextValue) => emit("update:modelValue", nextValue)
});

const handleValueChange = (nextValue) => {
  value.value = nextValue;

  if (nextValue?.start && nextValue?.end) {
    open.value = false;
  }
};

const formatDate = (date) => {
  if (!date) return "";
  return `${date.year}/${String(date.month).padStart(2, "0")}/${String(date.day).padStart(2, "0")}`;
};

const label = computed(() => {
  if (!value.value?.start || !value.value?.end) {
    return "选择时间范围";
  }

  return `${formatDate(value.value.start)} - ${formatDate(value.value.end)}`;
});
</script>
