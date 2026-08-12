<template>
  <main class="clipboard-window">
    <div class="clipboard-surface">
    <section class="clipboard-topbar">
      <ClipboardToolbar
        ref="toolbarRef"
        :tabs="tabs"
        :active-tab="activeTab"
        :hide-on-focus-loss="hideOnFocusLoss"
        :keyword="keyword"
        :placeholder="activePanel.placeholder"
        :filter="contentFilter"
        :begin-editing="beginClipboardEditing"
        :end-editing="endClipboardEditing"
        @update:active-tab="activeTab = $event"
        @update:keyword="keyword = $event"
        @clear-search="clearCurrentSearch"
        @update:filter="contentFilter = $event"
        @toggle-pin="toggleHideOnFocusLoss"
      />
    </section>

    <section
      class="clipboard-content"
      :class="{
        'is-list-panel': activePanel.type !== 'emoji-grid',
        'is-emoji-panel': activePanel.type === 'emoji-grid',
        'is-context-menu-active': contextMenuItemId !== null,
        'is-multi-select-active': multiSelectMode
      }"
    >
      <template v-if="activePanel.type === 'emoji-grid'">
        <CharacterCategoryRail
          :modes="emojiSectionModes"
          :mode="emojiSectionMode"
          :recent-category="recentCategory"
          :categories="emojiContentCategories"
          :active-category="activeEmojiCategory"
          :rail-focused="emojiFocusRegion === 'rail'"
          @update:mode="switchEmojiSectionMode"
          @select-category="scrollToEmojiCategory"
        />

        <ScrollArea
          v-if="emojiSectionMode !== 'emoji' || emojiResourcesReady"
          ref="scrollAreaRef"
          class="clipboard-scroll-area emoji-scroll-area"
          @pointermove="handleCharacterPointerMove"
          @pointerleave="hideCharacterTooltip"
          @wheel="cancelEmojiNavigation"
          @pointerdown="cancelEmojiNavigation"
        >
          <div class="emoji-virtual-spacer" :style="{ height: `${emojiVirtualTotalHeight}px` }">
            <template v-for="row in virtualEmojiRows" :key="row.id">
              <div
                v-if="row.type === 'header'"
                class="emoji-section-title"
                :style="{ transform: `translateY(${row.offset}px)` }"
              >
                {{ row.label }}
              </div>
              <div
                v-else-if="row.type === 'empty'"
                class="emoji-empty-state"
                :style="{ transform: `translateY(${row.offset}px)` }"
              >
                {{ row.label }}
              </div>
              <div
                v-else
                class="emoji-grid-row"
                :style="{
                  transform: `translateY(${row.offset}px)`,
                  gridTemplateColumns: `repeat(${emojiColumnCount}, minmax(${EMOJI_CELL_MIN_SIZE}px, 1fr))`
                }"
              >
                <template v-for="(emoji, index) in row.items" :key="emoji?.id ?? `empty-${row.id}-${index}`">
                  <CharacterCell
                    v-if="emoji"
                    :item="emoji"
                    :render-character="emoji.kind === 'symbol' || emojiResourcesReady"
                    :selected="emojiFocusRegion === 'grid' && selectedEmojiId === emoji.id"
                    @select="handleEmojiClick"
                  />
                  <span v-else class="emoji-grid-placeholder" aria-hidden="true" />
                </template>
              </div>
            </template>
          </div>
        </ScrollArea>

        <div v-else class="emoji-resource-state" :class="{ 'is-error': emojiResourcesFailed }">
          <template v-if="emojiResourcesFailed">
            表情资源未能加载
            <button type="button" @click="retryEmojiResources">重新加载</button>
          </template>
        </div>

        <CharacterTooltip
          ref="characterTooltipRef"
          :boundary-el="viewportRef"
        />
      </template>

      <div v-else-if="activeHistoryState.error.value" class="clipboard-history-state is-error">
        剪切板数据服务暂不可用
      </div>

      <div v-else-if="activeHistoryState.loading.value && !filteredItems.length" class="clipboard-history-state">
        正在加载剪切板记录…
      </div>

      <ClipboardSortableList
        ref="listRef"
        v-else
        :items="filteredItems"
        :item-height="ITEM_HEIGHT"
        :draggable="false"
        :locked="contextMenuItemId !== null"
        :search-enter-ids="searchEnterIds"
        :has-more="activeHistoryState.hasMore.value"
        :loading="activeHistoryState.loading.value"
        @rendered-items="rememberRenderedItems"
        @scroll="handleHistoryListScroll"
        @load-more="loadNextHistoryPage"
        @reorder="handleListReorder"
      >
        <template #item="{ item, offset, muted, dragging, hasDividerBefore, searchEnterOffset, dragEvents }">
          <ClipboardCard
            :item="item"
            :offset="offset"
            :muted="muted"
            :dragging="dragging"
            :context-selected="contextMenuItemId === item.id"
            :multi-selected="selectedItemIds.has(item.id)"
            :keyboard-selected="selectedListItemId === item.id"
            :has-divider-before="hasDividerBefore"
            :search-enter-offset="searchEnterOffset"
            v-on="dragEvents"
            @select="handleItemClick"
            @context-menu="showClipboardContextMenu"
            @activate="activateListItem"
          />
        </template>

        <template #preview="{ item }">
          <ClipboardCard :item="item" />
        </template>
      </ClipboardSortableList>
    </section>
    <Transition name="clipboard-selection-bar">
      <section v-if="multiSelectMode" class="clipboard-selection-bar">
        <span>已选择 {{ selectedItemIds.size }} 项</span>
        <div class="clipboard-selection-actions">
          <Button class="clipboard-selection-action" variant="ghost" size="icon-sm" type="button" @click="exitMultiSelectMode"><Icon :icon="exitLine" /></Button>
          <Button class="clipboard-selection-action is-destructive" variant="ghost" size="icon-sm" type="button"><Icon :icon="deleteLine" /></Button>
        </div>
      </section>
    </Transition>
    </div>
    <WindowResizeHandles variant="clipboard" />
  </main>
</template>

<script setup>
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { Icon } from '@iconify/vue'
import { createInstanceId, createRepeatGate, cycleIndex, moveIndex } from '@/lib/clipboard-keyboard'
import { createRetargetableScroller, getRevealTarget } from '@/lib/keyboard-scroll'
import { clipboardTooltipCoordinator } from '@/lib/tooltip-coordinator'
import { clipboardCommunication } from '@/communication/clipboard'
import { desktopCommunication } from '@/communication/desktop'
import { createRecentCharacterStore } from '@/features/character/recent-character-store.js'
import { createCharacterLayoutUnits, createCharacterLayoutRows, filterCharacterLayoutUnits } from '@/features/character/character-layout.js'
import { loadCharacterIcons } from '@/features/character/icon-loader.js'
import symbolData from '@/features/character/symbol-data.json'
import { emojiLoader } from '@/features/emoji/emoji-loader.js'
import { useClipboardHistory } from './composables/useClipboardHistory.js'
import { useForegroundHistoryRefresh } from './composables/useForegroundHistoryRefresh.js'
import { Button } from '@/components/ui/button'
import { clipboardDetail, clipboardDetailFilled } from '@/lib/icons/boxicons'
import { ScrollArea } from '@/components/ui/scroll-area'
import WindowResizeHandles from '@/components/window/WindowResizeHandles.vue'
import ClipboardCard from './components/ClipboardCard.vue'
import ClipboardSortableList from './components/ClipboardSortableList.vue'
import ClipboardToolbar from './components/ClipboardToolbar.vue'
import CharacterCategoryRail from './components/character/CharacterCategoryRail.vue'
import CharacterCell from './components/character/CharacterCell.vue'
import CharacterTooltip from './components/character/CharacterTooltip.vue'
import deleteLine from '@iconify-icons/mingcute/delete-2-line'
import exitLine from '@iconify-icons/mingcute/exit-line'
import emojiFill from '@iconify-icons/mingcute/emoji-fill'
import emojiLine from '@iconify-icons/mingcute/emoji-line'
import hashtagLine from '@iconify-icons/mingcute/hashtag-line'
import starFill from '@iconify-icons/mingcute/star-fill'
import starLine from '@iconify-icons/mingcute/star-line'

const activeTab = ref('clipboard')
const hideOnFocusLoss = ref(true)
const toolbarRef = ref(null)
const contentFilter = ref('all')
const contextMenuItemId = ref(null)
const multiSelectMode = ref(false)
const selectedItemIds = ref(new Set())
const selectedListItemId = ref(null)
const listRef = ref(null)
const selectedEmojiId = ref(null)
const emojiFocusRegion = ref('grid')
const clipboardEditing = ref(false)
const pasteInProgress = ref(false)
const clipboardHistory = useClipboardHistory()
const clipboardWindowVisible = ref(true)
const clipboardWindowFocused = ref(true)
const historyListAtTop = ref(true)
let historyRefreshPending = false
let contextMenuDismissedAt = 0
const emojiSectionMode = ref('emoji')
const recentCharacterStore = createRecentCharacterStore()
const initialRecentCharacters = recentCharacterStore.load()
const recentEmojiIds = ref(initialRecentCharacters.emoji)
const recentSymbolIds = ref(initialRecentCharacters.symbol)
const emojiResourceState = ref(emojiLoader.getState())
const emojiResourcesReady = computed(() => emojiResourceState.value.ready)
const emojiResourcesFailed = computed(() =>
  emojiResourceState.value.font.state === 'failed' || emojiResourceState.value.data.state === 'failed'
)
const activeEmojiCategory = ref('recent')
const emojiDataSet = ref([])
const emojiMessageSet = ref({ groups: [] })
const debouncedKeyword = ref('')
const searchEnterIds = ref([])
const renderedItemIds = ref([])
const characterTooltipRef = ref(null)
const hoveredCharacterId = ref(null)
let searchDebounceTimer
let searchEnterTimer
let unlistenClipboardFocus
let unlistenContextMenuClosed
let unlistenClipboardHidden
let unlistenClipboardShown
let unlistenClipboardNavigation
let unlistenSoftRestart
let unlistenContextMenuAction
let unlistenClipboardChanged
let unlistenClipCommitted
let unlistenClipUpdated
let unlistenClipDeleted
let unlistenConnectionResynced
let unlistenEmojiResources
let emojiNavigationFrame = 0
let emojiNavigationTarget = null
const directionalKeyRepeatGate = createRepeatGate(58)

const reportClipboardSubscriptionFailure = (name, error) => {
  // A failed optional host subscription must never prevent the navigation
  // subscription below from being installed. This is especially important in
  // Tauri development, where a stale WebView or a standalone preview can make
  // one event unavailable while the clipboard window itself is still usable.
  console.error(`[SparkClipboard] Unable to subscribe to ${name}`, error)
}

const toggleHideOnFocusLoss = async () => {
  const nextValue = !hideOnFocusLoss.value

  try {
    await desktopCommunication.window.setHideOnFocusLoss(nextValue)
    hideOnFocusLoss.value = nextValue
  } catch {
    // The standalone Vite preview has no native window host.
  }
}

const beginClipboardEditing = async () => {
  try {
    await clipboardCommunication.window.beginClipboardEditing()
  } catch {
    // Standalone Vite previews have no native window host; the input remains usable there.
  } finally {
    clipboardEditing.value = true
  }
}

const endClipboardEditing = async () => {
  try {
    await clipboardCommunication.window.endClipboardEditing()
  } catch {
    // Standalone Vite previews have no native window host.
  } finally {
    clipboardEditing.value = false
  }
}

const closeToolbarTooltips = () => {
  toolbarRef.value?.closeTooltips?.()
}

const closeTransientOverlays = () => {
  closeToolbarTooltips()
  hideCharacterTooltip()
}

const clearResidualDomFocus = () => {
  const focusedElement = document.activeElement
  if (focusedElement instanceof HTMLElement) focusedElement.blur()
}

const dismissTooltipsForWindowDeactivation = () => {
  clipboardTooltipCoordinator.suspend()
  clearResidualDomFocus()
  closeTransientOverlays()
}

const resumeTooltipsFromPointer = () => {
  clipboardTooltipCoordinator.resume()
}
const searchContext = reactive({
  clipboard: '',
  favorites: '',
  emoji: ''
})
const listOrderContext = reactive({
  clipboard: {
    pinned: [],
    normal: []
  },
  favorites: {
    pinned: [],
    normal: []
  }
})

const keyword = computed({
  get: () => searchContext[activeTab.value],
  set: (value) => {
    searchContext[activeTab.value] = value
  }
})

const clearCurrentSearch = () => {
  window.clearTimeout(searchDebounceTimer)
  searchContext[activeTab.value] = ''
  debouncedKeyword.value = ''
}

const buildHistoryRequest = () => ({
  pageSize: 50,
  keyword: debouncedKeyword.value || undefined,
  categories: contentFilter.value === 'all' ? undefined : [contentFilter.value]
})

const refreshCurrentHistory = async () => {
  if (activeTab.value === 'emoji') return
  // 定时同步不能打断正在浏览的长列表；回到顶部时再应用权威首页。
  if (!historyListAtTop.value) {
    historyRefreshPending = true
    return
  }
  try {
    await clipboardHistory.refresh(activeTab.value, buildHistoryRequest())
    ensureListSelection()
  } catch {
    // Worker 尚未连接、快照失效等状态保存在 composable，由界面后续统一展示。
  }
}

const foregroundHistoryRefresh = useForegroundHistoryRefresh({
  refresh: refreshCurrentHistory,
  isEligible: () => clipboardWindowVisible.value &&
    clipboardWindowFocused.value &&
    document.visibilityState === 'visible' &&
    ['clipboard', 'favorites'].includes(activeTab.value)
})

const refreshActiveHistory = () => foregroundHistoryRefresh.run()

const activateForegroundHistoryRefresh = () => foregroundHistoryRefresh.activate()

const handleHistoryListScroll = (top) => {
  const atTop = top <= 1
  const becameAtTop = atTop && !historyListAtTop.value
  historyListAtTop.value = atTop
  if (becameAtTop && historyRefreshPending) {
    historyRefreshPending = false
    activateForegroundHistoryRefresh()
  }
}

const loadNextHistoryPage = async () => {
  if (activeTab.value === 'emoji') return
  try {
    await clipboardHistory.loadMore(activeTab.value, buildHistoryRequest())
    ensureListSelection()
  } catch (error) {
    console.error('[SparkClipboard] load-more failed:', error)
    // 下一页失败时保留已经显示的卡片，错误状态由 composable 统一保存。
  }
}


const tabs = [
  {
    value: 'clipboard',
    label: '剪切板',
    tooltip: '剪切板',
    icon: clipboardDetail,
    activeIcon: clipboardDetailFilled
  },
  {
    value: 'favorites',
    label: '收藏夹',
    tooltip: '收藏夹',
    icon: starLine,
    activeIcon: starFill
  },
  {
    value: 'emoji',
    label: '表情符号',
    tooltip: '表情符号',
    icon: emojiLine,
    activeIcon: emojiFill
  }
]

const panels = reactive({
  clipboard: {
    title: '剪切板',
    description: '最近复制的文本、链接和代码片段会按时间沉淀在这里。',
    placeholder: '搜索剪切板',
    type: 'clip-list'
  },
  favorites: {
    title: '收藏夹',
    description: '收藏夹复用剪切板列表交互，只展示已固定的内容。',
    placeholder: '搜索收藏夹',
    type: 'clip-list'
  },
  emoji: {
    title: '表情符号',
    description: '快速查找常用表情，后续可按类别或使用频率排序。',
    placeholder: '搜索表情符号',
    type: 'emoji-grid'
  }
})

const activePanel = computed(() => panels[activeTab.value])
const activeHistoryState = computed(() => activeTab.value === 'favorites'
  ? clipboardHistory.favorites
  : clipboardHistory.clipboard)

const emojiSectionModes = [
  { value: 'emoji', label: 'Emoji', icon: emojiLine },
  { value: 'symbol', label: '符号', icon: hashtagLine }
]

const emojiIconFallbacks = {
  recent: emojiLine,
  'smileys-emotion': emojiLine,
  'people-body': emojiLine,
  component: emojiLine,
  'animals-nature': emojiLine,
  'food-drink': emojiLine,
  'travel-places': emojiLine,
  activities: emojiLine,
  objects: emojiLine,
  symbols: emojiLine,
  flags: emojiLine
}

const characterIconState = reactive({})
const symbolGroupConfig = Object.fromEntries(
  symbolData.groups.map((group) => [group.value, group])
)
const emojiGroupLabelConfig = Object.fromEntries(
  symbolData.emojiGroups.map((group) => [group.value, group])
)

const getConfiguredGroupLabel = (section, value, fallback = '') => {
  const config = section === 'symbol'
    ? symbolGroupConfig[value]
    : emojiGroupLabelConfig[value]

  return config?.label ?? fallback
}

const emojiGroupConfig = reactive(Object.fromEntries(
  symbolData.emojiGroups.map((group) => [
    group.value,
    {
      ...group,
      iconName: group.icon,
      icon: emojiIconFallbacks[group.value] ?? emojiLine
    }
  ])
))

const formatCodepoints = (value) =>
  Array.from(value)
    .map((char) => `U+${char.codePointAt(0).toString(16).toUpperCase()}`)
    .join(' ')

const normalizeEmoji = (emoji) => ({
  id: emoji.hexcode,
  value: emoji.unicode,
  label: emoji.label,
  tags: emoji.tags ?? [],
  group: emoji.group,
  kind: 'emoji',
  codepoint: formatCodepoints(emoji.unicode),
  searchText: [emoji.unicode, emoji.label, ...(emoji.tags ?? [])].join(' ').toLowerCase()
})

const createSymbol = (item) => {
  const codepoint = formatCodepoints(item.value)

  return {
    id: `symbol-${codepoint.replaceAll(' ', '-')}`,
    value: item.value,
    label: item.label,
    width: item.width,
    tags: [],
    kind: 'symbol',
    codepoint,
    searchText: [item.value, item.label, codepoint].join(' ').toLowerCase()
  }
}

const symbolGroups = reactive(symbolData.groups.map((group) => {
  const subgroups = group.subgroups?.map((subgroup) => {
    const items = subgroup.items.map(createSymbol)

    return {
      ...subgroup,
      items,
      layoutUnits: createCharacterLayoutUnits(items, subgroup.layout)
    }
  })
  const items = subgroups?.length
    ? subgroups.flatMap((subgroup) => subgroup.items)
    : group.items.map(createSymbol)

  return {
    ...group,
    iconName: group.icon,
    icon: emojiLine,
    items,
    subgroups,
    layoutUnits: subgroups?.some((subgroup) => subgroup.layout)
      ? subgroups.flatMap((subgroup) => subgroup.layoutUnits)
      : null
  }
}))

const loadConfiguredCharacterIcons = async () => {
  const iconConfigs = [
    ...symbolData.groups.map((group) => ({
      key: group.value,
      path: group.icon,
      scale: group.iconScale,
      strokeScale: group.iconStrokeScale,
      scaleX: group.iconScaleX,
      scaleY: group.iconScaleY
    })),
    ...symbolData.emojiGroups.map((group) => ({
      key: group.value,
      path: group.icon,
      scale: group.iconScale,
      strokeScale: group.iconStrokeScale,
      scaleX: group.iconScaleX,
      scaleY: group.iconScaleY
    }))
  ]
  const icons = await loadCharacterIcons(iconConfigs)

  for (const [groupValue, icon] of Object.entries(icons)) {
    characterIconState[groupValue] = icon

    for (const group of symbolGroups) {
      if (group.value === groupValue) {
        group.icon = icon
      }
    }

    for (const group of Object.values(emojiGroupConfig)) {
      if (group.value === groupValue) {
        group.icon = icon
      }
    }
  }
}

const applyRecentCharacterState = (state) => {
  recentEmojiIds.value = state.emoji
  recentSymbolIds.value = state.symbol
}

const recordRecentCharacter = (character) => {
  const kind = character?.kind
  const sourceId = character?.sourceId ?? character?.id
  if (!['emoji', 'symbol'].includes(kind) || !sourceId) return

  applyRecentCharacterState(recentCharacterStore.record(kind, sourceId))
  if (activeEmojiCategory.value === 'recent') {
    const recentItem = activeCharacterGroups.value
      .find((group) => group.value === 'recent')
      ?.items.find((item) => item.sourceId === sourceId)
    if (recentItem) selectedEmojiId.value = recentItem.id
  }
}

const syncEmojiResources = (state) => {
  emojiResourceState.value = state
  const data = emojiLoader.getData()
  if (data) {
    emojiDataSet.value = data.emojiData
    emojiMessageSet.value = data.emojiMessages
    applyRecentCharacterState(recentCharacterStore.prune(
      'emoji',
      data.emojiData.map((emoji) => emoji.hexcode)
    ))
  }

  if (state.data.state === 'ready' && activeTab.value === 'emoji') {
    void nextTick().then(() => {
      bindViewport()
      updateViewportHeight()
      ensureEmojiSelection()
    })
  }
}

const ensureEmojiResources = () => emojiLoader.ensureReady().catch(() => {})

const retryEmojiResources = () => {
  void ensureEmojiResources()
}

const emojiMessageGroups = computed(() =>
  [...(emojiMessageSet.value.groups ?? [])].sort((a, b) => a.order - b.order)
)

const normalizedEmoji = computed(() =>
  emojiDataSet.value
    .filter((emoji) => Number.isInteger(emoji.group) && emoji.unicode)
    .map(normalizeEmoji)
)

const emojiByHexcode = computed(() =>
  new Map(normalizedEmoji.value.map((emoji) => [emoji.id, emoji]))
)

const symbolById = computed(() =>
  symbolGroups.flatMap((group) => group.items).reduce((map, symbol) => {
    if (!map.has(symbol.id)) {
      map.set(symbol.id, symbol)
    }

    return map
  }, new Map())
)

const recentEmojiItems = computed(() =>
  recentEmojiIds.value
    .map((id) => emojiByHexcode.value.get(id))
    .filter(Boolean)
)

const recentSymbolItems = computed(() =>
  recentSymbolIds.value
    .map((id) => symbolById.value.get(id))
    .filter(Boolean)
)

const recentVisibleRowCount = computed(() => {
  if (emojiColumnCount.value > 18) {
    return 1
  }

  if (emojiColumnCount.value < 6) {
    return 4
  }

  if (emojiColumnCount.value < 8) {
    return 3
  }

  return 2
})

const recentVisibleCount = computed(() => emojiColumnCount.value * recentVisibleRowCount.value)

const emojiDataGroups = computed(() => [
  {
    value: 'recent',
    label: emojiGroupConfig.recent.label,
    icon: emojiGroupConfig.recent.icon,
    items: recentEmojiItems.value.slice(0, recentVisibleCount.value)
  },
  ...emojiMessageGroups.value
    .filter((messageGroup) => messageGroup.key !== 'component')
    .map((messageGroup) => {
      const config = emojiGroupConfig[messageGroup.key] ?? {}

      return {
        value: messageGroup.key,
        label: config.label ?? messageGroup.message,
        icon: config.icon ?? emojiLine,
        items: normalizedEmoji.value.filter((emoji) => emoji.group === messageGroup.order)
      }
    })
    .filter((group) => group.items.length > 0)
])

const symbolDataGroups = computed(() => [
  {
    value: 'recent',
    label: getConfiguredGroupLabel('emoji', 'recent', '最近使用'),
    icon: emojiGroupConfig.recent.icon,
    items: recentSymbolItems.value.slice(0, recentVisibleCount.value)
  },
  ...symbolGroups
])

const activeCharacterGroups = computed(() => {
  const section = emojiSectionMode.value
  const groups = section === 'emoji' ? emojiDataGroups.value : symbolDataGroups.value

  return groups.map((group) => {
    const items = group.items.map((item, index) => {
      const sourceId = item.sourceId ?? item.id

      return {
        ...item,
        sourceId,
        id: createInstanceId(section, group.value, index, sourceId)
      }
    })
    const itemBySourceItem = new Map(group.items.map((item, index) => [item, items[index]]))

    return {
      ...group,
      label: getConfiguredGroupLabel(section, group.value, group.label),
      items,
      layoutUnits: group.layoutUnits?.map((unit) => unit.type === 'block'
        ? {
            ...unit,
            items: unit.items.map((item) => itemBySourceItem.get(item)).filter(Boolean)
          }
        : {
            ...unit,
            item: itemBySourceItem.get(unit.item)
          }),
      subgroups: group.subgroups?.map((subgroup) => ({
        ...subgroup,
        items: subgroup.items
          .map((item) => itemBySourceItem.get(item))
          .filter(Boolean)
      }))
    }
  })
})

const recentCategory = computed(() => {
  const group = activeCharacterGroups.value.find((item) => item.value === 'recent')

  return group
    ? {
        value: group.value,
        label: group.label,
        icon: group.icon
      }
    : null
})

const emojiContentCategories = computed(() =>
  activeCharacterGroups.value
    .filter((group) => group.value !== 'recent')
    .map((group) => ({
      value: group.value,
      label: group.label,
      icon: group.icon
    }))
)

const filteredItems = computed(() => {
  if (activePanel.value.type === 'emoji-grid') return []
  return activeTab.value === 'favorites'
    ? clipboardHistory.favorites.items.value
    : clipboardHistory.clipboard.items.value
})

const allVisibleEmojis = computed(() => filteredEmojiGroups.value.flatMap((group) => group.items))

const ensureListSelection = () => {
  if (activePanel.value.type === 'emoji-grid') return
  if (!filteredItems.value.some((item) => item.id === selectedListItemId.value)) {
    selectedListItemId.value = filteredItems.value[0]?.id ?? null
  }
}

const selectListByDelta = (delta, scrollProfile = 'single') => {
  ensureListSelection()
  const currentIndex = filteredItems.value.findIndex((item) => item.id === selectedListItemId.value)
  const nextIndex = moveIndex(currentIndex < 0 ? 0 : currentIndex, delta, filteredItems.value.length)
  if (nextIndex < 0) return
  selectedListItemId.value = filteredItems.value[nextIndex].id
  listRef.value?.scrollToIndex?.(nextIndex, scrollProfile)
}

const activateListItem = (item) => {
  if (!item || multiSelectMode.value || contextMenuItemId.value) return
  selectedListItemId.value = item.id
}

const emitClipboardItemCommand = async (item) => {
  if (!item || pasteInProgress.value) return
  pasteInProgress.value = true
  try {
    await endClipboardEditing()
    // This is the only Vue paste entry point. The communication layer owns
    // restore -> hide -> foreground validation -> native Ctrl+V.
    await clipboardCommunication.history.pasteToPreviousFocus(item.id)
    closeTransientOverlays()
    exitMultiSelectMode()
  } catch (error) {
    // Keep content out of WebView diagnostics, but never hide the stable
    // communication code: otherwise a failed native paste looks like a dead click.
    console.error('[SparkClipboard] paste-to-previous-focus failed', {
      id: item.id,
      code: error?.code ?? 'INTERNAL_ERROR'
    })
  } finally {
    pasteInProgress.value = false
  }
}

const ITEM_HEIGHT = 44
const EMOJI_HEADER_HEIGHT = 24
const EMOJI_ROW_HEIGHT = 34
const EMOJI_CELL_MIN_SIZE = 28
const OVERSCAN = 4
const KEYBOARD_REVEAL_GAP = 4

const scrollAreaRef = ref(null)
const viewportRef = ref(null)
const scrollTop = ref(0)
const viewportHeight = ref(0)
const viewportWidth = ref(0)
const emojiKeyboardScroller = createRetargetableScroller(() => viewportRef.value)

let resizeObserver

const filteredEmojiGroups = computed(() => {
  const value = debouncedKeyword.value.trim().toLowerCase()

  if (!value) {
    return activeCharacterGroups.value
  }

  return activeCharacterGroups.value
    .map((group) => {
      const matches = (item) => group.value === 'recent' || item.searchText.includes(value)
      const layoutUnits = group.layoutUnits
        ? filterCharacterLayoutUnits(group.layoutUnits, matches)
        : null
      const items = layoutUnits
        ? layoutUnits.flatMap((unit) => unit.type === 'block' ? unit.items : [unit.item])
        : group.items.filter(matches)

      return {
        ...group,
        items,
        layoutUnits,
        subgroups: group.subgroups?.map((subgroup) => ({
          ...subgroup,
          items: subgroup.items.filter(matches)
        })).filter((subgroup) => subgroup.items.length > 0)
      }
    })
    .filter((group) => group.items.length > 0)
})

const emojiColumnCount = computed(() => Math.max(4, Math.floor((viewportWidth.value - 12) / EMOJI_CELL_MIN_SIZE)))

const emojiRows = computed(() => {
  let offset = 0

  return filteredEmojiGroups.value.flatMap((group) => {
    const rows = [{
      id: `${group.value}-header`,
      type: 'header',
      value: group.value,
      label: group.label,
      offset,
      height: EMOJI_HEADER_HEIGHT
    }]

    offset += EMOJI_HEADER_HEIGHT

    if (group.value === 'recent' && group.items.length === 0) {
      rows.push({
        id: `${group.value}-empty`,
        type: 'empty',
        value: group.value,
        label: '暂无最近使用',
        offset,
        height: EMOJI_ROW_HEIGHT
      })
      offset += EMOJI_ROW_HEIGHT
      return rows
    }

    if (group.layoutUnits?.length) {
      const layoutRows = createCharacterLayoutRows(group.layoutUnits, emojiColumnCount.value)

      for (let index = 0; index < layoutRows.length; index += 1) {
        rows.push({
          id: `${group.value}-layout-row-${index}-${emojiColumnCount.value}`,
          type: 'emoji',
          value: group.value,
          items: layoutRows[index],
          offset,
          height: EMOJI_ROW_HEIGHT
        })
        offset += EMOJI_ROW_HEIGHT
      }

      return rows
    }

    const subgroups = group.subgroups?.length
      ? group.subgroups
      : [{ value: group.value, items: group.items }]

    for (const subgroup of subgroups) {
      for (let index = 0; index < subgroup.items.length; index += emojiColumnCount.value) {
        rows.push({
          id: `${group.value}-${subgroup.value}-row-${index}-${emojiColumnCount.value}`,
          type: 'emoji',
          value: group.value,
          items: subgroup.items.slice(index, index + emojiColumnCount.value),
          offset,
          height: EMOJI_ROW_HEIGHT
        })
        offset += EMOJI_ROW_HEIGHT
      }
    }

    return rows
  })
})

const emojiSectionOffsets = computed(() =>
  emojiRows.value.reduce((offsets, row) => {
    if (row.type === 'header') {
      offsets[row.value] = row.offset
    }

    return offsets
  }, {})
)

const emojiCategories = computed(() => [
  recentCategory.value,
  ...emojiContentCategories.value
].filter(Boolean))

const emojiPositionById = computed(() => {
  const positions = new Map()
  emojiRows.value.forEach((row) => {
    if (row.type !== 'emoji') return
    row.items.forEach((item, column) => {
      if (item) positions.set(item.id, { row, column })
    })
  })
  return positions
})

const ensureEmojiSelection = () => {
  if (!allVisibleEmojis.value.some((item) => item.id === selectedEmojiId.value)) {
    selectedEmojiId.value = allVisibleEmojis.value[0]?.id ?? null
  }
}

const scrollEmojiIntoView = (emojiId, scrollProfile = 'single') => {
  const position = emojiPositionById.value.get(emojiId)
  if (!position || !viewportRef.value) return
  const top = position.row.offset
  const target = getRevealTarget({
    top,
    height: position.row.height,
    scrollTop: viewportRef.value.scrollTop,
    viewportHeight: viewportRef.value.clientHeight,
    inset: KEYBOARD_REVEAL_GAP
  })
  if (target !== null) {
    emojiKeyboardScroller.scrollTo(target, {
      responseMs: scrollProfile === 'repeat' ? 58 : 140
    })
  }
}

const selectEmojiByDirection = (key, scrollProfile = 'single') => {
  ensureEmojiSelection()
  const position = emojiPositionById.value.get(selectedEmojiId.value)
  if (!position) return
  const emojiRowsOnly = emojiRows.value.filter((row) => row.type === 'emoji')
  const rowIndex = emojiRowsOnly.findIndex((row) => row.id === position.row.id)
  if (key === 'ArrowLeft' && position.column === 0) {
    emojiFocusRegion.value = 'rail'
    activeEmojiCategory.value = position.row.value
    return
  }
  let nextRow = position.row
  let nextColumn = position.column
  if (key === 'ArrowLeft') nextColumn -= 1
  if (key === 'ArrowRight') nextColumn += 1
  if (key === 'ArrowUp') nextRow = emojiRowsOnly[Math.max(0, rowIndex - 1)]
  if (key === 'ArrowDown') nextRow = emojiRowsOnly[Math.min(emojiRowsOnly.length - 1, rowIndex + 1)]
  if (!nextRow) return
  nextColumn = Math.max(0, Math.min(nextRow.items.length - 1, nextColumn))
  selectedEmojiId.value = nextRow.items[nextColumn]?.id ?? selectedEmojiId.value
  activeEmojiCategory.value = nextRow.value
  scrollEmojiIntoView(selectedEmojiId.value, scrollProfile)
}

const selectEmojiCategory = (delta, scrollProfile = 'single') => {
  const categories = emojiCategories.value
  const currentIndex = categories.findIndex((item) => item.value === activeEmojiCategory.value)
  const next = categories[moveIndex(Math.max(0, currentIndex), delta, categories.length)]
  if (next) scrollToEmojiCategory(next.value, scrollProfile)
}

const emojiVirtualTotalHeight = computed(() =>
  emojiRows.value.reduce((total, row) => total + row.height, 0)
)

const virtualEmojiRows = computed(() => {
  const top = scrollTop.value - EMOJI_ROW_HEIGHT * OVERSCAN
  const bottom = scrollTop.value + viewportHeight.value + EMOJI_ROW_HEIGHT * OVERSCAN

  return emojiRows.value.filter((row) => row.offset + row.height >= top && row.offset <= bottom)
})

const visibleCharacterById = computed(() => {
  const entries = virtualEmojiRows.value
    .filter((row) => row.type === 'emoji')
    .flatMap((row) => row.items.filter(Boolean).map((item) => [item.id, item]))

  return new Map(entries)
})

const handleListScroll = () => {
  scrollTop.value = viewportRef.value?.scrollTop ?? 0
  hideCharacterTooltip()

  if (activePanel.value.type === 'emoji-grid') {
    const currentRow = [...emojiRows.value]
      .reverse()
      .find((row) => row.type === 'header' && row.offset <= scrollTop.value + 4)

    if (currentRow && !emojiNavigationTarget) {
      activeEmojiCategory.value = currentRow.value
    }
  }
}

const resetClipboardSession = async () => {
  activeTab.value = 'clipboard'
  contentFilter.value = 'all'
  searchContext.clipboard = ''
  searchContext.favorites = ''
  searchContext.emoji = ''
  toolbarRef.value?.resetToDefault?.()
    emojiFocusRegion.value = 'grid'
    activeEmojiCategory.value = 'recent'
    selectedEmojiId.value = null
    // Reset scroll and list state in the same tick as the show event so the
    // re-opened panel renders directly at the first item without a visible
    // "jump back" animation.
    listRef.value?.scrollToTop?.()
    await nextTick()
    selectedListItemId.value = filteredItems.value[0]?.id ?? null
    ensureEmojiSelection()
}

const updateViewportHeight = () => {
  viewportHeight.value = viewportRef.value?.clientHeight ?? 0
  viewportWidth.value = viewportRef.value?.clientWidth ?? 0
}

const bindViewport = () => {
  viewportRef.value?.removeEventListener('scroll', handleListScroll)
  resizeObserver?.disconnect()
  viewportRef.value = scrollAreaRef.value?.$el?.querySelector('[data-slot="scroll-area-viewport"]') ?? null
  viewportRef.value?.addEventListener('scroll', handleListScroll, { passive: true })
  if (viewportRef.value && resizeObserver) {
    resizeObserver.observe(viewportRef.value)
  }
}

watch(keyword, (value) => {
  window.clearTimeout(searchDebounceTimer)
  searchDebounceTimer = window.setTimeout(() => {
    debouncedKeyword.value = value
  }, 100)
}, { immediate: true })

watch([activeTab, debouncedKeyword, emojiSectionMode], async () => {
  if (activeTab.value === 'emoji' && emojiSectionMode.value === 'emoji') {
    void ensureEmojiResources()
  }

  await nextTick()
  bindViewport()
  if (viewportRef.value) {
    viewportRef.value.scrollTop = 0
  }
  scrollTop.value = 0
  activeEmojiCategory.value = 'recent'
  updateViewportHeight()
})

const rememberRenderedItems = (ids) => {
  renderedItemIds.value = ids
}

watch([activeTab, debouncedKeyword, contentFilter], () => {
  historyListAtTop.value = true
  historyRefreshPending = false
  void refreshActiveHistory()
  ensureListSelection()
  const rendered = new Set(renderedItemIds.value)
  searchEnterIds.value = filteredItems.value
    .filter((item) => !rendered.has(item.id))
    .map((item) => item.id)

  window.clearTimeout(searchEnterTimer)
  searchEnterTimer = window.setTimeout(() => {
    searchEnterIds.value = []
  }, 220)
}, { flush: 'sync' })

watch([activeTab, debouncedKeyword, emojiSectionMode], () => {
  if (activeTab.value === 'emoji') {
    ensureEmojiSelection()
  }
})

onMounted(async () => {
  unlistenEmojiResources = emojiLoader.subscribe(syncEmojiResources)
  void loadConfiguredCharacterIcons()
  applyRecentCharacterState(recentCharacterStore.prune(
    'symbol',
    symbolGroups.flatMap((group) => group.items).map((symbol) => symbol.id)
  ))
  activateForegroundHistoryRefresh()
  await nextTick()
  await new Promise((resolve) => window.requestAnimationFrame(resolve))
  emojiLoader.prewarm()
  bindViewport()
  updateViewportHeight()
  resizeObserver = new ResizeObserver(updateViewportHeight)
  if (viewportRef.value) {
    resizeObserver.observe(viewportRef.value)
  }
  // Browsing navigation arrives from ClipboardCommunication. DOM keydown is
  // deliberately retained only for the real, temporary search-editing state.
  window.addEventListener('keydown', handleEditingKeydown, true)
  window.addEventListener('blur', handleWindowBlur)
  window.addEventListener('pointermove', resumeTooltipsFromPointer, { passive: true })
  window.addEventListener('message', handleHostMessage)
  window.chrome?.webview?.addEventListener?.('message', handleHostMessage)
  document.addEventListener('visibilitychange', handleVisibilityChange)

  // Install the input path before every non-essential subscription. Previously
  // an exception from any earlier await aborted onMounted and made a successful
  // Rust `clipboard-navigation` emit look like a Vue navigation failure.
  try {
    unlistenClipboardNavigation = await clipboardCommunication.events.onNavigation((payload) => {
      const action = navigationActionAliases[payload?.action] ?? payload?.action
      console.debug('[SparkClipboard] clipboard navigation received', {
        action,
        editing: clipboardEditing.value,
        activeTab: activeTab.value,
        itemCount: filteredItems.value.length,
        selectedId: selectedListItemId.value
      })
      handleClipboardNavigation(payload)
    })
    console.debug('[SparkClipboard] clipboard navigation subscription ready')
  } catch (error) {
    reportClipboardSubscriptionFailure('clipboard-navigation', error)
  }

  try {
    unlistenClipboardFocus = await desktopCommunication.window.events.onFocusChanged((focused) => {
      clipboardWindowFocused.value = focused
      if (!focused) {
        dismissTooltipsForWindowDeactivation()
      } else {
        activateForegroundHistoryRefresh()
      }
    })
  } catch {
    // The standalone Vite preview has no native window host.
  }

  try {
    unlistenContextMenuClosed = await clipboardCommunication.contextMenu.events.onClosed(() => {
      contextMenuItemId.value = null
      contextMenuDismissedAt = performance.now()
    })
  } catch {
    // The standalone Vite preview has no native window host.
  }

  try {
    unlistenContextMenuAction = await clipboardCommunication.contextMenu.events.onAction(async (payload) => {
      if (payload?.command === 'multi-select') {
        multiSelectMode.value = true
        selectedItemIds.value = new Set(payload.target?.itemId ? [payload.target.itemId] : [])
        return
      }

      const source = payload?.target?.source
      const id = payload?.target?.itemId
      if (!id || !['clipboard', 'favorites'].includes(source)) return

      try {
        if (payload.command === 'pin') {
          await clipboardHistory.setPinned(source, id, !payload.target.pinned)
          // 置顶状态参与排序，完整卡片替换后仍以权威首页消除重排差异。
          await refreshActiveHistory()
        } else if (payload.command === 'favorite') {
          await clipboardHistory.setFavorite(source, id, !payload.target.favorite)
        } else if (payload.command === 'delete') {
          await clipboardHistory.deleteItem(source, id)
        }
      } catch (error) {
        if (error?.code === 'NOT_FOUND') {
          clipboardHistory.remove('clipboard', id)
          clipboardHistory.remove('favorites', id)
        }
        // 其它错误不做乐观修改，避免 Vue 与真实数据源失同步。
      }
    })
  } catch (error) {
    reportClipboardSubscriptionFailure('clipboard context-menu action', error)
  }

  try {
    unlistenClipboardChanged = await clipboardCommunication.events.onChanged(() => {
      foregroundHistoryRefresh.requestEventRefresh()
    })
  } catch (error) {
    reportClipboardSubscriptionFailure('clipboard.changed', error)
  }

  try {
    unlistenClipCommitted = await clipboardCommunication.events.onCommitted((payload) => {
      if (!payload?.item || typeof payload.item.id !== 'string') return
      if (!clipboardHistory.applyCommitted(payload.item)) {
        foregroundHistoryRefresh.requestEventRefresh()
      }
    })
  } catch (error) {
    reportClipboardSubscriptionFailure('clip.committed', error)
  }

  try {
    unlistenClipUpdated = await clipboardCommunication.events.onUpdated(async (payload) => {
      const id = payload?.id
      const source = activeTab.value
      if (!id || !['clipboard', 'favorites'].includes(source)) return
      const previous = (source === 'favorites' ? clipboardHistory.favorites : clipboardHistory.clipboard)
        .items.value.find((item) => item.id === id)
      try {
        const updated = await clipboardHistory.refreshItem(source, id)
        const membershipChanged = source === 'favorites' && Boolean(previous) !== Boolean(updated.favorite)
        const sortChanged = previous?.pinned !== updated.pinned
        if (membershipChanged || sortChanged || (!previous && source === 'favorites' && updated.favorite)) {
          await refreshActiveHistory()
        }
      } catch (error) {
        if (error?.code === 'NOT_FOUND') {
          clipboardHistory.remove('clipboard', id)
          clipboardHistory.remove('favorites', id)
          return
        }
        // 条目已不在当前快照或窗口不可见时，下次刷新会得到权威列表。
      }
    })
  } catch (error) {
    reportClipboardSubscriptionFailure('clip.updated', error)
  }

  try {
    unlistenClipDeleted = await clipboardCommunication.events.onDeleted((payload) => {
      const id = payload?.id
      if (!id) return
      clipboardHistory.remove('clipboard', id)
      clipboardHistory.remove('favorites', id)
    })
  } catch (error) {
    reportClipboardSubscriptionFailure('clip.deleted', error)
  }

  try {
    unlistenConnectionResynced = await clipboardCommunication.events.onResynced(() => {
      contextMenuItemId.value = null
      exitMultiSelectMode()
      historyListAtTop.value = true
      activateForegroundHistoryRefresh()
    })
  } catch (error) {
    reportClipboardSubscriptionFailure('connection.resynced', error)
  }

  try {
    unlistenClipboardHidden = await clipboardCommunication.events.onWindowHidden(async () => {
      clipboardWindowVisible.value = false
      activateForegroundHistoryRefresh()
      dismissTooltipsForWindowDeactivation()
      exitMultiSelectMode()
      contextMenuItemId.value = null
    })
  } catch {
    // The standalone Vite preview has no native window host.
  }

  try {
    unlistenClipboardShown = await clipboardCommunication.events.onWindowShown(async () => {
      clipboardWindowVisible.value = true
      historyListAtTop.value = true
      activateForegroundHistoryRefresh()
      await resetClipboardSession()
    })
  } catch {
    // The standalone Vite preview has no native window host.
  }

  try {
    unlistenSoftRestart = await desktopCommunication.events.onSoftRestart(resetClipboardSession)
  } catch {
    // The standalone Vite preview has no native window host.
  }
})

onBeforeUnmount(() => {
  foregroundHistoryRefresh.dispose()
  clipboardHistory.dispose()
  viewportRef.value?.removeEventListener('scroll', handleListScroll)
  resizeObserver?.disconnect()
  window.clearTimeout(searchDebounceTimer)
  window.clearTimeout(searchEnterTimer)
  emojiKeyboardScroller.cancel()
  emojiLoader.cancelPendingPrewarm()
  window.removeEventListener('keydown', handleEditingKeydown, true)
  window.removeEventListener('blur', handleWindowBlur)
  window.removeEventListener('pointermove', resumeTooltipsFromPointer)
  window.removeEventListener('message', handleHostMessage)
  window.chrome?.webview?.removeEventListener?.('message', handleHostMessage)
  document.removeEventListener('visibilitychange', handleVisibilityChange)
  unlistenClipboardFocus?.()
  unlistenContextMenuClosed?.()
  unlistenClipboardHidden?.()
  unlistenClipboardShown?.()
  unlistenClipboardNavigation?.()
  unlistenSoftRestart?.()
  unlistenContextMenuAction?.()
  unlistenClipboardChanged?.()
  unlistenClipCommitted?.()
  unlistenClipUpdated?.()
  unlistenClipDeleted?.()
  unlistenConnectionResynced?.()
  unlistenEmojiResources?.()
})

const handleHostMessage = (event) => {
  const payload = event?.data ?? event?.detail
  if (payload?.action === 'clipboard:refresh-requested') void refreshActiveHistory()
}

const handleItemClick = (item) => {
  if (multiSelectMode.value) {
    const next = new Set(selectedItemIds.value)
    next.has(item.id) ? next.delete(item.id) : next.add(item.id)
    selectedItemIds.value = next
    return
  }
  selectedListItemId.value = item.id
  void emitClipboardItemCommand(item)
}

const exitMultiSelectMode = () => {
  multiSelectMode.value = false
  selectedItemIds.value = new Set()
}

const showClipboardContextMenu = async (event, item) => {
  event.preventDefault()

  if (contextMenuItemId.value || performance.now() - contextMenuDismissedAt < 180) {
    try {
      await clipboardCommunication.contextMenu.hide()
    } catch {
      // 独立 Vite 预览没有原生窗口宿主。
    }
    return
  }

  contextMenuItemId.value = item.id

  try {
    await clipboardCommunication.contextMenu.open({
      x: event.screenX,
      y: event.screenY,
      target: {
        source: activeTab.value,
        panelType: activePanel.value.type,
        itemId: item.id,
        pinned: item.pinned,
        favorite: item.favorite,
        capabilities: item.capabilities
      }
    })
  } catch {
    // 独立 Vite 预览没有原生窗口宿主；不再回退到旧的 DOM 菜单。
    contextMenuItemId.value = null
  }
}

const emitClipboardWindowCommand = (command) => {
  const payload = {
    action: 'clipboard:window-command',
    command
  }

  window.chrome?.webview?.postMessage?.(payload)
  window.webkit?.messageHandlers?.sparkClipboard?.postMessage?.(payload)
  window.dispatchEvent(new CustomEvent('sparkclipboard:window-command', { detail: payload }))
}

const shouldHandleNavigationRepeat = (action, repeat) => directionalKeyRepeatGate.shouldHandle({
  key: action,
  repeat: Boolean(repeat)
})

const navigationActionAliases = Object.freeze({
  MovePrevious: 'movePrevious',
  MoveNext: 'moveNext',
  MoveLeft: 'moveLeft',
  MoveRight: 'moveRight',
  Confirm: 'confirm',
  Dismiss: 'dismiss',
  FocusNext: 'focusNext',
  FocusPrevious: 'focusPrevious',
  PreviewStart: 'previewStart',
  PreviewEnd: 'previewEnd'
})

const hasActiveClipboardTextInput = () => {
  const target = document.activeElement
  return clipboardEditing.value
    && (target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement || target?.isContentEditable)
}

const handleClipboardNavigation = (event) => {
  // The public contract uses lower camel case. Accept the equivalent Pascal
  // form during the Rust/Vue rollout so an event cannot be silently lost if a
  // host serializes its enum name before the bridge is refreshed.
  const action = navigationActionAliases[event?.action] ?? event?.action
  if (hasActiveClipboardTextInput() || typeof action !== 'string') return

  const scrollProfile = event.repeat ? 'repeat' : 'single'
  const isDirectional = ['movePrevious', 'moveNext', 'moveLeft', 'moveRight'].includes(action)
  if (isDirectional && !shouldHandleNavigationRepeat(action, event.repeat)) return

  if (action === 'focusNext' || action === 'focusPrevious') {
    const index = tabs.findIndex((tab) => tab.value === activeTab.value)
    const delta = action === 'focusPrevious' ? -1 : 1
    activeTab.value = tabs[cycleIndex(index, delta, tabs.length)]?.value ?? activeTab.value
    toolbarRef.value?.resetToDefault?.()
    return
  }

  if (action === 'dismiss') {
    if (toolbarRef.value?.handleEscape?.()) return
    closeTransientOverlays()
    // Esc with no transient UI closes the panel itself.
    void clipboardCommunication.window.hide()
    return
  }

  if (action === 'confirm') {
    if (activePanel.value.type === 'emoji-grid') {
      const emoji = allVisibleEmojis.value.find((item) => item.id === selectedEmojiId.value)
      if (emoji) handleEmojiClick(emoji)
      return
    }
    void emitClipboardItemCommand(filteredItems.value.find((item) => item.id === selectedListItemId.value))
    return
  }

  if (activePanel.value.type !== 'emoji-grid') {
    if (action === 'movePrevious') selectListByDelta(-1, scrollProfile)
    if (action === 'moveNext') selectListByDelta(1, scrollProfile)
    return
  }

  if (emojiFocusRegion.value === 'rail') {
    if (action === 'movePrevious') selectEmojiCategory(-1, scrollProfile)
    if (action === 'moveNext') selectEmojiCategory(1, scrollProfile)
    if (action === 'moveRight') emojiFocusRegion.value = 'grid'
    return
  }

  const directionByAction = {
    movePrevious: 'ArrowUp',
    moveNext: 'ArrowDown',
    moveLeft: 'ArrowLeft',
    moveRight: 'ArrowRight'
  }
  const direction = directionByAction[action]
  if (direction) selectEmojiByDirection(direction, scrollProfile)
}

const handleEditingKeydown = (event) => {
  if (!clipboardEditing.value || event.defaultPrevented || event.isComposing) return

  const target = event.target
  const isTextInput = target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement || target?.isContentEditable
  if (!isTextInput) return

  // Text input remains ordinary DOM/IME input. Only the existing empty-search
  // back action and Escape are handled locally while editing.
  const shouldLeaveSearch = event.key === 'Escape'
    || (event.key === 'Backspace' && !target.value)
  if (shouldLeaveSearch && toolbarRef.value?.handleEscape?.()) event.preventDefault()
}

const handleWindowBlur = () => {
  clipboardWindowFocused.value = false
  activateForegroundHistoryRefresh()
  dismissTooltipsForWindowDeactivation()
}

const handleVisibilityChange = () => {
  if (document.hidden) {
    dismissTooltipsForWindowDeactivation()
    return
  }
  activateForegroundHistoryRefresh()
}

const handleListReorder = ({ group, fromIndex, toIndex }) => {
  const order = listOrderContext[activeTab.value]?.[group]

  if (!order) {
    return
  }

  const groupItems = filteredItems.value.filter((item) =>
    group === 'pinned' ? item.pinned : !item.pinned
  )
  const ids = groupItems.map((item) => item.id)
  const current = order.length ? [...order] : ids
  const [moved] = current.splice(fromIndex, 1)

  if (!moved) {
    return
  }

  current.splice(toIndex, 0, moved)
  order.splice(0, order.length, ...current)

  const payload = {
    action: 'clipboard:list-reorder',
    source: activeTab.value,
    group,
    order: current
  }

  window.chrome?.webview?.postMessage?.(payload)
  window.webkit?.messageHandlers?.sparkClipboard?.postMessage?.(payload)
  window.dispatchEvent(new CustomEvent('sparkclipboard:list-reorder', { detail: payload }))
}

const scrollToEmojiCategory = (category, scrollProfile = 'single') => {
  activeEmojiCategory.value = category
  emojiFocusRegion.value = 'rail'
  selectedEmojiId.value = filteredEmojiGroups.value.find((group) => group.value === category)?.items[0]?.id ?? selectedEmojiId.value

  const viewport = viewportRef.value
  if (!viewport) return

  const target = emojiSectionOffsets.value[category] ?? 0
  emojiNavigationTarget = target
  if (emojiNavigationFrame) window.cancelAnimationFrame(emojiNavigationFrame)
  emojiKeyboardScroller.scrollTo(target, {
    responseMs: scrollProfile === 'repeat' ? 58 : 140
  })

  const settle = () => {
    if (!viewportRef.value || emojiNavigationTarget !== target) return
    if (Math.abs(viewportRef.value.scrollTop - target) <= 1) {
      emojiNavigationTarget = null
      emojiNavigationFrame = 0
      return
    }
    emojiNavigationFrame = window.requestAnimationFrame(settle)
  }
  emojiNavigationFrame = window.requestAnimationFrame(settle)
}

const cancelEmojiNavigation = () => {
  emojiNavigationTarget = null
  emojiKeyboardScroller.cancel()
  if (emojiNavigationFrame) {
    window.cancelAnimationFrame(emojiNavigationFrame)
    emojiNavigationFrame = 0
  }
}

const switchEmojiSectionMode = (mode) => {
  emojiSectionMode.value = mode
  activeEmojiCategory.value = 'recent'
  hideCharacterTooltip()
}

const showCharacterTooltip = (event, item) => {
  hoveredCharacterId.value = item.id
  characterTooltipRef.value?.show(event, item)
}

const hideCharacterTooltip = () => {
  hoveredCharacterId.value = null
  characterTooltipRef.value?.hide()
}

const handleCharacterPointerMove = (event) => {
  const target = event.target instanceof Element
    ? event.target.closest('.emoji-grid-card')
    : null
  const id = target?.dataset?.characterId

  if (!id) {
    if (hoveredCharacterId.value) {
      hideCharacterTooltip()
    }
    return
  }

  if (hoveredCharacterId.value === id) {
    return
  }

  const item = visibleCharacterById.value.get(id)

  if (!item) {
    hideCharacterTooltip()
    return
  }

  selectedEmojiId.value = item.id
  emojiFocusRegion.value = 'grid'

  showCharacterTooltip({
    currentTarget: target,
    clientY: event.clientY
  }, item)
}

const handleEmojiClick = async (emoji) => {
  selectedEmojiId.value = emoji.id
  emojiFocusRegion.value = 'grid'
  if (!emoji?.value) return
  try {
    await clipboardCommunication.window.pasteText(emoji.value)
    recordRecentCharacter(emoji)
  } catch (error) {
    // The panel stays open when the native paste cannot complete, so the user
    // can retry or dismiss manually.
    console.error('[SparkClipboard] emoji paste failed', {
      code: error?.code,
      message: error?.message
    })
  }
}

</script>
