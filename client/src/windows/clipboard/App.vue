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
                <CharacterCell
                  v-for="emoji in row.items"
                  :key="emoji.id"
                  :item="emoji"
                  :render-character="emoji.kind === 'symbol' || emojiResourcesReady"
                  :selected="emojiFocusRegion === 'grid' && selectedEmojiId === emoji.id"
                  @select="handleEmojiClick"
                />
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
import dogLine from '@iconify-icons/mingcute/dog-line'
import deleteLine from '@iconify-icons/mingcute/delete-2-line'
import exitLine from '@iconify-icons/mingcute/exit-line'
import emojiFill from '@iconify-icons/mingcute/emoji-fill'
import emojiLine from '@iconify-icons/mingcute/emoji-line'
import eyeglassLine from '@iconify-icons/mingcute/eyeglass-line'
import flagLine from '@iconify-icons/mingcute/flag-1-line'
import flowerLine from '@iconify-icons/mingcute/flower-2-line'
import fontLine from '@iconify-icons/mingcute/font-line'
import formulaLine from '@iconify-icons/mingcute/formula-line'
import gameLine from '@iconify-icons/mingcute/game-2-line'
import happyLine from '@iconify-icons/mingcute/happy-line'
import handLine from '@iconify-icons/mingcute/hand-line'
import hashtagLine from '@iconify-icons/mingcute/hashtag-line'
import keyboardLine from '@iconify-icons/mingcute/keyboard-line'
import magicLine from '@iconify-icons/mingcute/magic-2-line'
import numbersLine from '@iconify-icons/mingcute/numbers-09-sort-ascending-line'
import omegaLine from '@iconify-icons/mingcute/omega-line'
import paletteLine from '@iconify-icons/mingcute/palette-line'
import parenthesesLine from '@iconify-icons/mingcute/parentheses-line'
import pumpkinLine from '@iconify-icons/mingcute/pumpkin-lantern-line'
import restaurantLine from '@iconify-icons/mingcute/fork-knife-line'
import starFill from '@iconify-icons/mingcute/star-fill'
import starLine from '@iconify-icons/mingcute/star-line'
import timeLine from '@iconify-icons/mingcute/time-line'
import translateLine from '@iconify-icons/mingcute/translate-line'
import travelLine from '@iconify-icons/mingcute/airplane-line'
import bookLine from '@iconify-icons/mingcute/book-line'
import currencyLine from '@iconify-icons/mingcute/currency-dollar-line'
import arrowLine from '@iconify-icons/mingcute/arrow-right-line'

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
let emojiCategoryFollowTimer = 0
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

const emojiGroupConfig = {
  recent: { label: '最近使用', icon: timeLine },
  'smileys-emotion': { label: '笑脸与情绪', icon: emojiLine },
  'people-body': { label: '人物与手势', icon: handLine },
  component: { label: '组件', icon: paletteLine },
  'animals-nature': { label: '动物与自然', icon: dogLine },
  'food-drink': { label: '食物与饮品', icon: restaurantLine },
  'travel-places': { label: '旅行与地点', icon: travelLine },
  activities: { label: '活动', icon: pumpkinLine },
  objects: { label: '物品', icon: eyeglassLine },
  symbols: { label: '符号', icon: omegaLine },
  flags: { label: '旗帜', icon: flagLine }
}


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

const createSymbol = (value, label) => ({
  id: `symbol-${formatCodepoints(value).replaceAll(' ', '-')}`,
  value,
  label,
  tags: [],
  kind: 'symbol',
  codepoint: formatCodepoints(value),
  searchText: [value, label, formatCodepoints(value)].join(' ').toLowerCase()
})

const createSymbolGroup = (value, label, icon, entries) => ({
  value,
  label,
  icon,
  items: entries.map(([symbol, name]) => createSymbol(symbol, name))
})

const symbolGroups = [
  createSymbolGroup('zh-punctuation', '中文常见标点符号', keyboardLine, [
    ['，', '中文逗号'], ['。', '中文句号'], ['、', '顿号'], ['；', '中文分号'], ['：', '中文冒号'], ['？', '中文问号'], ['！', '中文感叹号'], ['“', '左双引号'], ['”', '右双引号'], ['‘', '左单引号'], ['’', '右单引号'], ['《', '左书名号'], ['》', '右书名号'], ['（', '左圆括号'], ['）', '右圆括号'], ['—', '破折号'], ['…', '省略号'], ['·', '间隔号']
  ]),
  createSymbolGroup('en-punctuation', '英文常见标点符号', fontLine, [
    [',', '英文逗号'], ['.', '英文句号'], [';', '英文分号'], [':', '英文冒号'], ['?', '英文问号'], ['!', '英文感叹号'], ['"', '双引号'], ["'", '单引号'], ['-', '连字符'], ['_', '下划线'], ['/', '斜杠'], ['\\', '反斜杠'], ['@', 'At 符号'], ['&', '与号'], ['*', '星号'], ['#', '井号'], ['%', '百分号'], ['~', '波浪号']
  ]),
  createSymbolGroup('brackets', '各种括号', parenthesesLine, [
    ['(', '左圆括号'], [')', '右圆括号'], ['[', '左方括号'], [']', '右方括号'], ['{', '左花括号'], ['}', '右花括号'], ['〈', '左尖括号'], ['〉', '右尖括号'], ['「', '左直角引号'], ['」', '右直角引号'], ['『', '左双直角引号'], ['』', '右双直角引号'], ['【', '左黑方括号'], ['】', '右黑方括号'], ['〔', '左龟甲括号'], ['〕', '右龟甲括号']
  ]),
  createSymbolGroup('currency', '货币符号', currencyLine, [
    ['¥', '人民币符号'], ['$', '美元符号'], ['€', '欧元符号'], ['£', '英镑符号'], ['₩', '韩元符号'], ['₽', '卢布符号'], ['₹', '印度卢比符号'], ['₺', '土耳其里拉符号'], ['₫', '越南盾符号'], ['₿', '比特币符号'], ['¢', '分币符号'], ['¤', '通用货币符号']
  ]),
  createSymbolGroup('math', '数学符号', formulaLine, [
    ['+', '加号'], ['−', '减号'], ['×', '乘号'], ['÷', '除号'], ['=', '等号'], ['≠', '不等号'], ['≈', '约等于'], ['≤', '小于等于'], ['≥', '大于等于'], ['∞', '无穷大'], ['√', '平方根'], ['∑', '求和'], ['∏', '连乘'], ['∫', '积分'], ['∂', '偏微分'], ['π', '圆周率'], ['°', '度'], ['‰', '千分号']
  ]),
  createSymbolGroup('arrows', '箭头符号', arrowLine, [
    ['←', '左箭头'], ['↑', '上箭头'], ['→', '右箭头'], ['↓', '下箭头'], ['↔', '左右箭头'], ['↕', '上下箭头'], ['↖', '左上箭头'], ['↗', '右上箭头'], ['↘', '右下箭头'], ['↙', '左下箭头'], ['⇒', '双线右箭头'], ['⇐', '双线左箭头'], ['⇑', '双线上箭头'], ['⇓', '双线下箭头'], ['➜', '粗右箭头'], ['➤', '箭头指示']
  ]),
  createSymbolGroup('serial', '序号', numbersLine, [
    ['①', '圆圈数字一'], ['②', '圆圈数字二'], ['③', '圆圈数字三'], ['④', '圆圈数字四'], ['⑤', '圆圈数字五'], ['⑥', '圆圈数字六'], ['⑦', '圆圈数字七'], ['⑧', '圆圈数字八'], ['⑨', '圆圈数字九'], ['⑩', '圆圈数字十'], ['Ⅰ', '罗马数字一'], ['Ⅱ', '罗马数字二'], ['Ⅲ', '罗马数字三'], ['Ⅳ', '罗马数字四'], ['Ⅴ', '罗马数字五'], ['Ⅵ', '罗马数字六']
  ]),
  createSymbolGroup('pinyin', '拼音注音', translateLine, [
    ['ā', '拼音 a 一声'], ['á', '拼音 a 二声'], ['ǎ', '拼音 a 三声'], ['à', '拼音 a 四声'], ['ē', '拼音 e 一声'], ['é', '拼音 e 二声'], ['ě', '拼音 e 三声'], ['è', '拼音 e 四声'], ['ī', '拼音 i 一声'], ['í', '拼音 i 二声'], ['ǐ', '拼音 i 三声'], ['ì', '拼音 i 四声'], ['ō', '拼音 o 一声'], ['ó', '拼音 o 二声'], ['ǒ', '拼音 o 三声'], ['ò', '拼音 o 四声'], ['ū', '拼音 u 一声'], ['ǘ', '拼音 ü 二声']
  ]),
  createSymbolGroup('bopomofo', '注音', keyboardLine, [
    ['ㄅ', '注音符号 ㄅ'], ['ㄆ', '注音符号 ㄆ'], ['ㄇ', '注音符号 ㄇ'], ['ㄈ', '注音符号 ㄈ'], ['ㄉ', '注音符号 ㄉ'], ['ㄊ', '注音符号 ㄊ'], ['ㄋ', '注音符号 ㄋ'], ['ㄌ', '注音符号 ㄌ'], ['ㄍ', '注音符号 ㄍ'], ['ㄎ', '注音符号 ㄎ'], ['ㄏ', '注音符号 ㄏ'], ['ㄐ', '注音符号 ㄐ'], ['ㄑ', '注音符号 ㄑ'], ['ㄒ', '注音符号 ㄒ'], ['ㄓ', '注音符号 ㄓ'], ['ㄔ', '注音符号 ㄔ'], ['ㄕ', '注音符号 ㄕ'], ['ㄖ', '注音符号 ㄖ']
  ]),
  createSymbolGroup('japanese', '日文', translateLine, [
    ['あ', '平假名 a'], ['い', '平假名 i'], ['う', '平假名 u'], ['え', '平假名 e'], ['お', '平假名 o'], ['か', '平假名 ka'], ['き', '平假名 ki'], ['く', '平假名 ku'], ['け', '平假名 ke'], ['こ', '平假名 ko'], ['ア', '片假名 a'], ['イ', '片假名 i'], ['ウ', '片假名 u'], ['エ', '片假名 e'], ['オ', '片假名 o'], ['カ', '片假名 ka'], ['キ', '片假名 ki'], ['ク', '片假名 ku'], ['ケ', '片假名 ke'], ['コ', '片假名 ko']
  ]),
  createSymbolGroup('greek', '希腊文', omegaLine, [
    ['Α', '希腊大写 Alpha'], ['Β', '希腊大写 Beta'], ['Γ', '希腊大写 Gamma'], ['Δ', '希腊大写 Delta'], ['Ε', '希腊大写 Epsilon'], ['Ζ', '希腊大写 Zeta'], ['Η', '希腊大写 Eta'], ['Θ', '希腊大写 Theta'], ['Λ', '希腊大写 Lambda'], ['Ω', '希腊大写 Omega'], ['α', '希腊小写 Alpha'], ['β', '希腊小写 Beta'], ['γ', '希腊小写 Gamma'], ['δ', '希腊小写 Delta'], ['ε', '希腊小写 Epsilon'], ['θ', '希腊小写 Theta'], ['λ', '希腊小写 Lambda'], ['ω', '希腊小写 Omega']
  ]),
  createSymbolGroup('cyrillic', '俄文字母', fontLine, [
    ['А', '俄文大写 A'], ['Б', '俄文大写 Be'], ['В', '俄文大写 Ve'], ['Г', '俄文大写 Ge'], ['Д', '俄文大写 De'], ['Е', '俄文大写 Ie'], ['Ж', '俄文大写 Zhe'], ['З', '俄文大写 Ze'], ['И', '俄文大写 I'], ['Й', '俄文大写 Short I'], ['К', '俄文大写 Ka'], ['Л', '俄文大写 El'], ['а', '俄文小写 a'], ['б', '俄文小写 be'], ['в', '俄文小写 ve'], ['г', '俄文小写 ge'], ['д', '俄文小写 de'], ['ж', '俄文小写 zhe']
  ]),
  createSymbolGroup('radicals', '汉字偏旁', bookLine, [
    ['一', '一部'], ['丨', '竖部'], ['丶', '点部'], ['丿', '撇部'], ['乙', '乙部'], ['亅', '亅部'], ['二', '二部'], ['亠', '亠部'], ['人', '人部'], ['儿', '儿部'], ['入', '入部'], ['八', '八部'], ['冂', '冂部'], ['冖', '冖部'], ['冫', '两点水'], ['几', '几部'], ['凵', '凵部'], ['刀', '刀部'], ['力', '力部'], ['勹', '勹部']
  ])
]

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
  new Map(symbolGroups.flatMap((group) => group.items).map((symbol) => [symbol.id, symbol]))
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
    label: '最近使用',
    icon: timeLine,
    items: recentSymbolItems.value.slice(0, recentVisibleCount.value)
  },
  ...symbolGroups
])

const activeCharacterGroups = computed(() => {
  const section = emojiSectionMode.value
  const groups = section === 'emoji' ? emojiDataGroups.value : symbolDataGroups.value

  return groups.map((group) => ({
    ...group,
    items: group.items.map((item, index) => ({
      ...item,
      sourceId: item.sourceId ?? item.id,
      id: createInstanceId(section, group.value, index, item.sourceId ?? item.id)
    }))
  }))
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
    .map((group) => ({
      ...group,
      items: group.value === 'recent'
        ? group.items
        : group.items.filter((emoji) => emoji.searchText.includes(value))
    }))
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

    for (let index = 0; index < group.items.length; index += emojiColumnCount.value) {
      rows.push({
        id: `${group.value}-row-${index}-${emojiColumnCount.value}`,
        type: 'emoji',
        value: group.value,
        items: group.items.slice(index, index + emojiColumnCount.value),
        offset,
        height: EMOJI_ROW_HEIGHT
      })
      offset += EMOJI_ROW_HEIGHT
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
    row.items.forEach((item, column) => positions.set(item.id, { row, column }))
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
    .flatMap((row) => row.items.map((item) => [item.id, item]))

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
      window.clearTimeout(emojiCategoryFollowTimer)
      emojiCategoryFollowTimer = window.setTimeout(() => {
        if (!emojiNavigationTarget) activeEmojiCategory.value = currentRow.value
      }, 90)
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
  window.clearTimeout(emojiCategoryFollowTimer)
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
  window.clearTimeout(emojiCategoryFollowTimer)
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
  activeEmojiCategory.value = emojiPositionById.value.get(item.id)?.row.value ?? activeEmojiCategory.value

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
