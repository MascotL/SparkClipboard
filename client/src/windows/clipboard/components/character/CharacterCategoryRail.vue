<template>
  <aside class="emoji-category-rail" aria-label="表情分类">
    <TooltipProvider :delay-duration="250">
      <Tooltip v-for="item in modes" :key="item.value" :open="isTooltipOpen(`mode:${item.value}`)" :ignore-non-keyboard-focus="true" @update:open="(open) => setTooltip(`mode:${item.value}`, open)">
        <TooltipTrigger as-child>
          <Button
            variant="ghost"
            size="icon-sm"
            :class="[
              'emoji-category-button size-6',
              mode === item.value && 'is-selected'
            ]"
            type="button"
            tabindex="-1"
            :aria-label="item.label"
            :aria-pressed="mode === item.value"
            @click="selectMode(item.value)"
          >
            <Icon :icon="item.icon" />
          </Button>
        </TooltipTrigger>
        <TooltipContent side="right">
          {{ item.label }}
        </TooltipContent>
      </Tooltip>

      <div class="emoji-category-separator" />

      <Tooltip v-if="recentCategory" :key="recentCategory.value" :open="isTooltipOpen(`category:${recentCategory.value}`)" :ignore-non-keyboard-focus="true" @update:open="(open) => setTooltip(`category:${recentCategory.value}`, open)">
        <TooltipTrigger as-child>
          <Button
            variant="ghost"
            size="icon-sm"
            :class="[
              'emoji-category-button size-6',
              activeCategory === recentCategory.value && 'is-selected',
              railFocused && activeCategory === recentCategory.value && 'is-keyboard-selected'
            ]"
            type="button"
            tabindex="-1"
            :aria-label="recentCategory.label"
            :aria-pressed="activeCategory === recentCategory.value"
            @click="selectCategory(recentCategory.value)"
          >
            <Icon :icon="recentCategory.icon" />
          </Button>
        </TooltipTrigger>
        <TooltipContent side="right">
          {{ recentCategory.label }}
        </TooltipContent>
      </Tooltip>

      <div class="emoji-category-separator" />

      <div
        class="emoji-category-scroll-frame"
        :class="{
          'has-top-fade': showTopFade,
          'has-bottom-fade': showBottomFade
        }"
      >
        <div ref="categoryScrollerRef" class="emoji-category-scroll" @scroll="updateScrollFades">
        <Tooltip v-for="category in categories" :key="category.value" :open="isTooltipOpen(`category:${category.value}`)" :ignore-non-keyboard-focus="true" @update:open="(open) => setTooltip(`category:${category.value}`, open)">
          <TooltipTrigger as-child>
            <Button
              variant="ghost"
              size="icon-sm"
              :class="[
                'emoji-category-button size-6',
                activeCategory === category.value && 'is-selected',
                railFocused && activeCategory === category.value && 'is-keyboard-selected'
              ]"
              type="button"
              tabindex="-1"
              :aria-label="category.label"
              :aria-pressed="activeCategory === category.value"
              :data-category-value="category.value"
              @click="selectCategory(category.value)"
            >
              <Icon :icon="category.icon" />
            </Button>
          </TooltipTrigger>
          <TooltipContent side="right">
            {{ category.label }}
          </TooltipContent>
        </Tooltip>
        </div>
      </div>
    </TooltipProvider>
  </aside>
</template>

<script setup>
import { nextTick, onBeforeUnmount, ref, watch } from 'vue'
import { Icon } from '@iconify/vue'
import { Button } from '@/components/ui/button'
import { Tooltip, TooltipContent, TooltipProvider, TooltipTrigger } from '@/components/ui/tooltip'
import { createRetargetableScroller } from '@/lib/keyboard-scroll'
import { clipboardTooltipCoordinator } from '@/lib/tooltip-coordinator'

const props = defineProps({
  modes: {
    type: Array,
    required: true
  },
  mode: {
    type: String,
    required: true
  },
  recentCategory: {
    type: Object,
    default: null
  },
  categories: {
    type: Array,
    required: true
  },
  activeCategory: {
    type: String,
    required: true
  },
  railFocused: {
    type: Boolean,
    default: false
  }
})

const emit = defineEmits(['update:mode', 'select-category'])

const isTooltipOpen = (id) => clipboardTooltipCoordinator.isOpen(`emoji-rail:${id}`)
const setTooltip = (id, open) => {
  if (open) clipboardTooltipCoordinator.open(`emoji-rail:${id}`)
  else clipboardTooltipCoordinator.close(`emoji-rail:${id}`)
}
const selectMode = (value) => {
  clipboardTooltipCoordinator.closeAll()
  emit('update:mode', value)
}
const selectCategory = (value) => {
  clipboardTooltipCoordinator.closeAll()
  emit('select-category', value)
}

const categoryScrollerRef = ref(null)
const categoryScroller = createRetargetableScroller(() => categoryScrollerRef.value, {
  requestFrame: (callback) => window.requestAnimationFrame(callback),
  cancelFrame: (frame) => window.cancelAnimationFrame(frame)
})
const showTopFade = ref(false)
const showBottomFade = ref(false)

const updateScrollFades = () => {
  const scroller = categoryScrollerRef.value

  if (!scroller) {
    showTopFade.value = false
    showBottomFade.value = false
    return
  }

  showTopFade.value = scroller.scrollTop > 1
  showBottomFade.value = scroller.scrollTop + scroller.clientHeight < scroller.scrollHeight - 1
}

const scrollActiveCategoryIntoView = async () => {
  await nextTick()

  const scroller = categoryScrollerRef.value
  const selectorValue = window.CSS?.escape?.(props.activeCategory) ?? props.activeCategory
  const activeButton = scroller?.querySelector(`[data-category-value="${selectorValue}"]`)

  if (activeButton) {
    const scrollerRect = scroller.getBoundingClientRect()
    const buttonRect = activeButton.getBoundingClientRect()
    const top = scroller.scrollTop + buttonRect.top - scrollerRect.top
    const bottom = top + activeButton.offsetHeight
    const visibleTop = scroller.scrollTop
    const visibleBottom = visibleTop + scroller.clientHeight
    const target = top < visibleTop
      ? top
      : bottom > visibleBottom
        ? bottom - scroller.clientHeight
        : null

    if (target !== null) {
      categoryScroller.scrollTo(target, { responseMs: 72 })
    } else {
      categoryScroller.cancel()
    }
  }
  updateScrollFades()
}

watch(() => props.activeCategory, scrollActiveCategoryIntoView, { immediate: true })
watch(() => props.categories, scrollActiveCategoryIntoView)

onBeforeUnmount(() => {
  categoryScroller.cancel()
})
</script>
