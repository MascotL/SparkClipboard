<template>
  <main class="clipboard-context-menu-window">
    <nav ref="menuRef" class="clipboard-context-menu" aria-label="剪切板项目菜单">
      <template v-for="entry in entries" :key="entry.id">
        <div v-if="entry.type === 'separator'" class="clipboard-context-menu-separator" />
        <button
          v-else
          class="clipboard-context-menu-item"
          :class="{ 'is-muted': entry.disabled, 'is-destructive': entry.destructive }"
          type="button"
          :disabled="entry.disabled"
          @click="runCommand(entry.id)"
        >
          <Icon :icon="entry.icon" />
          {{ entry.label }}
        </button>
      </template>
    </nav>
  </main>
</template>

<script setup>
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { Icon } from '@iconify/vue'
import { clipboardCommunication } from '@/communication/clipboard'
import { buildClipboardContextMenu } from '@/lib/popup-menu'
import { usePopupMenuLayout } from '@/lib/popup-menu-layout'

const target = ref(null)
const menuRef = ref(null)
const entries = computed(() => target.value ? buildClipboardContextMenu(target.value) : [])
const { activate } = usePopupMenuLayout('clipboard-context-menu', menuRef)
let unlistenTarget

const runCommand = async (command) => {
  try {
    await clipboardCommunication.contextMenu.run(command)
  } catch {
    // 独立 Vite 预览没有原生窗口宿主，因此不执行任何实体操作。
  }
}

onMounted(async () => {
  try {
    target.value = await clipboardCommunication.contextMenu.getTarget()
    unlistenTarget = await clipboardCommunication.contextMenu.events.onTarget((nextTarget) => {
      target.value = nextTarget
      activate()
    })
    const pending = await clipboardCommunication.contextMenu.isPending()
    if (pending && target.value) activate()
  } catch {
    // 独立 Vite 预览没有原生窗口宿主。
  }
})

onBeforeUnmount(() => unlistenTarget?.())
</script>
