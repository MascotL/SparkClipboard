<template>
  <div class="clipboard-toolbar">
    <div class="clipboard-drag-handle" data-tauri-drag-region aria-label="拖拽窗口"><Icon :icon="dragIcon" /></div>
    <div class="clipboard-toolbar-viewport">
      <Transition :name="transitionName" mode="out-in" @after-enter="focusSearchInput">
        <section v-if="page === 'default'" key="default" class="clipboard-toolbar-page">
          <TooltipProvider :delay-duration="250">
            <div class="clipboard-toolbar-button-row">
              <Tooltip v-for="item in tabs" :key="item.value" :open="tooltip === item.value" :ignore-non-keyboard-focus="true" @update:open="(open) => setTooltip(item.value, open)">
              <TooltipTrigger as-child>
                <Button variant="ghost" size="icon-sm" :class="['clipboard-icon-button size-6', activeTab === item.value && 'is-selected']" type="button" :aria-label="tabLabel(item)" :aria-pressed="activeTab === item.value" @click="activateTab(item)">
                  <span class="clipboard-icon-wrap" :data-active="activeTab === item.value" :data-filterable="isFilterable(item)">
                    <Icon class="clipboard-icon clipboard-icon--idle" :icon="item.icon" />
                    <Icon class="clipboard-icon clipboard-icon--active" :icon="item.activeIcon" />
                    <Icon v-if="isFilterable(item)" class="clipboard-icon clipboard-icon--filter" :icon="filterFill" />
                  </span>
                </Button>
              </TooltipTrigger>
              <TooltipContent side="bottom">{{ tabLabel(item) }}</TooltipContent>
              </Tooltip>
              <Tooltip :open="tooltip === 'pin'" :ignore-non-keyboard-focus="true" @update:open="(open) => setTooltip('pin', open)">
              <TooltipTrigger as-child>
                <Button variant="ghost" size="icon-sm" :class="['clipboard-icon-button size-6', !hideOnFocusLoss && 'is-selected']" type="button" aria-label="置顶" :aria-pressed="!hideOnFocusLoss" @click="emit('toggle-pin')">
                  <span class="clipboard-icon-wrap" :data-active="!hideOnFocusLoss"><Icon class="clipboard-icon clipboard-icon--idle" :icon="pinLine" /><Icon class="clipboard-icon clipboard-icon--active" :icon="pin2Fill" /></span>
                </Button>
              </TooltipTrigger>
              <TooltipContent side="bottom">置顶</TooltipContent>
              </Tooltip>
              <Tooltip :open="tooltip === 'search'" :ignore-non-keyboard-focus="true" @update:open="(open) => setTooltip('search', open)">
              <TooltipTrigger as-child><Button class="clipboard-icon-button size-6" variant="ghost" size="icon-sm" type="button" aria-label="搜索" @click="openSearch('default')"><Icon :icon="searchLine" /></Button></TooltipTrigger>
              <TooltipContent side="bottom">搜索</TooltipContent>
              </Tooltip>
            </div>
          </TooltipProvider>
        </section>
        <section v-else-if="page === 'search'" key="search" class="clipboard-toolbar-page clipboard-toolbar-search-page">
          <Button class="clipboard-toolbar-plain-button" variant="ghost" size="icon-sm" type="button" aria-label="返回" @click="goBack"><Icon :icon="leftLine" /></Button>
          <Input ref="searchInputRef" v-model="keywordModel" class="clipboard-search h-6 px-1.5" type="search" :placeholder="searchPlaceholder" />
        </section>
        <section v-else key="filter" class="clipboard-toolbar-page clipboard-toolbar-filter-page">
          <Button class="clipboard-toolbar-plain-button" variant="ghost" size="icon-sm" type="button" aria-label="返回" @click="goBack"><Icon :icon="leftLine" /></Button>
          <TooltipProvider :delay-duration="250">
            <Tooltip v-for="option in filterOptions" :key="option.value" :open="tooltip === `filter-${option.value}`" :ignore-non-keyboard-focus="true" @update:open="(open) => setTooltip(`filter-${option.value}`, open)">
              <TooltipTrigger as-child><Button :class="['clipboard-icon-button size-6', filter === option.value && 'is-selected']" variant="ghost" size="icon-sm" type="button" :aria-label="option.label" :aria-pressed="filter === option.value" @click="toggleFilter(option.value)"><Icon :icon="option.icon" /></Button></TooltipTrigger>
              <TooltipContent side="bottom">{{ option.label }}</TooltipContent>
            </Tooltip>
            <Tooltip :open="tooltip === 'filter-search'" :ignore-non-keyboard-focus="true" @update:open="(open) => setTooltip('filter-search', open)">
              <TooltipTrigger as-child><Button class="clipboard-icon-button size-6" variant="ghost" size="icon-sm" type="button" :aria-label="searchPlaceholder" @click="openSearch('filter')"><Icon :icon="searchLine" /></Button></TooltipTrigger>
              <TooltipContent side="bottom">{{ searchPlaceholder }}</TooltipContent>
            </Tooltip>
          </TooltipProvider>
        </section>
      </Transition>
    </div>
  </div>
</template>

<script setup>
import { computed, nextTick, ref } from 'vue'
import { Icon } from '@iconify/vue'
import qlementineIcons from '@iconify-json/qlementine-icons/icons.json'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Tooltip, TooltipContent, TooltipProvider, TooltipTrigger } from '@/components/ui/tooltip'
import filterFill from '@iconify-icons/mingcute/filter-fill'
import folderLine from '@iconify-icons/mingcute/folder-line'
import leftLine from '@iconify-icons/mingcute/left-line'
import pinLine from '@iconify-icons/mingcute/pin-line'
import pin2Fill from '@iconify-icons/mingcute/pin-2-fill'
import searchLine from '@iconify-icons/mingcute/search-line'
import textLine from '@iconify-icons/mingcute/text-2-line'
import imageLine from '@iconify-icons/lucide/image'
import { clipboardTooltipCoordinator } from '@/lib/tooltip-coordinator'

const props = defineProps({ tabs: { type: Array, required: true }, activeTab: { type: String, required: true }, hideOnFocusLoss: { type: Boolean, required: true }, keyword: { type: String, required: true }, placeholder: { type: String, default: '搜索' }, filter: { type: String, default: 'all' }, beginEditing: { type: Function, default: async () => {} }, endEditing: { type: Function, default: async () => {} } })
const emit = defineEmits(['update:active-tab', 'update:keyword', 'update:filter', 'toggle-pin', 'clear-search'])
const dragIcon = qlementineIcons.icons['drag-16']
const page = ref('default')
const searchOrigin = ref('default')
const direction = ref('forward')
const searchInputRef = ref(null)
const transitionName = computed(() => direction.value === 'forward' ? 'clipboard-toolbar-forward' : 'clipboard-toolbar-back')
const keywordModel = computed({ get: () => props.keyword, set: (value) => emit('update:keyword', value) })
const filterOptions = [{ value: 'text', label: '文本', icon: textLine }, { value: 'image', label: '图片', icon: imageLine }, { value: 'file', label: '文件', icon: folderLine }]
const isFilterable = (item) => ['clipboard', 'favorites'].includes(item.value)
const filterLabel = computed(() => ({ text: '文本', image: '图片', file: '文件' }[props.filter] ?? '全部内容'))
const searchPlaceholder = computed(() => props.filter === 'all' ? props.placeholder : `搜索${filterLabel.value}`)
const tabLabel = (item) => props.activeTab === item.value && isFilterable(item) ? '筛选' : item.tooltip
const tooltip = computed(() => clipboardTooltipCoordinator.activeId.value?.startsWith('clipboard-toolbar:')
  ? clipboardTooltipCoordinator.activeId.value.slice('clipboard-toolbar:'.length)
  : null)
const setTooltip = (key, open) => {
  if (open) clipboardTooltipCoordinator.open(`clipboard-toolbar:${key}`)
  else clipboardTooltipCoordinator.close(`clipboard-toolbar:${key}`)
}
const closeTooltips = () => { clipboardTooltipCoordinator.closeAll() }
const openPage = (nextPage) => { closeTooltips(); direction.value = 'forward'; page.value = nextPage }
const openSearch = (origin) => { searchOrigin.value = origin; openPage('search') }
const goBack = () => {
  closeTooltips()
  direction.value = 'back'
  if (page.value === 'search') {
    void props.endEditing()
    emit('clear-search')
  }
  if (page.value === 'search' && searchOrigin.value === 'filter') {
    page.value = 'filter'
    return
  }
  if (page.value === 'filter') emit('update:filter', 'all')
  page.value = 'default'
}
const activateTab = (item) => { if (props.activeTab === item.value && isFilterable(item)) openPage('filter'); else emit('update:active-tab', item.value) }
const toggleFilter = (value) => emit('update:filter', props.filter === value ? 'all' : value)
const focusSearchInput = async () => { if (page.value === 'search') { await props.beginEditing(); await nextTick(); searchInputRef.value?.$el?.focus?.() } }
const handleEscape = () => { if (page.value === 'default') return false; goBack(); return true }
const openSearchForCurrentPage = () => openSearch(page.value === 'filter' ? 'filter' : 'default')
const hasSearchText = () => page.value === 'search' && Boolean(props.keyword)
const resetToDefault = () => {
  closeTooltips()
  direction.value = 'back'
  if (page.value === 'search') void props.endEditing()
  page.value = 'default'
  emit('update:filter', 'all')
}
defineExpose({ closeTooltips, handleEscape, goBack, hasSearchText, openSearchForCurrentPage, resetToDefault })
</script>
