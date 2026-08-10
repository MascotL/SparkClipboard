<template>
  <main class="tray-popup-window">
    <nav ref="menuRef" class="tray-popup-menu" aria-label="任务栏右键菜单">
      <template v-for="entry in entries" :key="entry.id">
        <div v-if="entry.type === 'separator'" class="tray-popup-separator" />
        <button
          v-else
          class="tray-popup-item"
          :class="{ 'is-muted': entry.disabled, 'is-destructive': entry.destructive }"
          type="button"
          :disabled="entry.disabled"
          @click="emitTrayCommand(entry.id)"
        >
          <Icon :icon="entry.icon" />
          {{ entry.label }}
        </button>
      </template>
    </nav>
  </main>
</template>

<script setup>
import { computed, onMounted, ref } from 'vue'
import { Icon } from '@iconify/vue'
import { desktopCommunication } from '@/communication/desktop'
import { buildTrayMenu } from '@/lib/popup-menu'
import { usePopupMenuLayout } from '@/lib/popup-menu-layout'

const clipboardCount = 128
const menuRef = ref(null)
const entries = computed(() => buildTrayMenu(clipboardCount))
const { activate } = usePopupMenuLayout('tray-menu', menuRef)

onMounted(async () => {
  try {
    await desktopCommunication.tray.events.onRequested(activate)
    if (await desktopCommunication.popup.isPending('tray-menu')) activate()
  } catch {
    // Standalone Vite preview does not have the native popup host.
  }
})

const emitTrayCommand = async (command) => {
  try {
    if (command === 'exit') {
      await desktopCommunication.app.exit()
      return
    }
    if (command === 'restart') {
      await desktopCommunication.app.restart()
      return
    }
    if (command === 'main-menu') await desktopCommunication.window.showMain()
    else if (command === 'clipboard') await desktopCommunication.window.showClipboard()
    // Every menu action dismisses the popup; Rust also releases its
    // outside-click ownership when the tray window is hidden.
    await desktopCommunication.window.hideCurrent()
    return
  } catch {
    // Fall back to the legacy WebView2 host during standalone frontend preview.
  }

  const payload = {
    action: 'tray-menu:command',
    command
  }

  window.chrome?.webview?.postMessage?.(payload)
  window.webkit?.messageHandlers?.sparkClipboard?.postMessage?.(payload)
  window.dispatchEvent(new CustomEvent('sparkclipboard:tray-menu-command', { detail: payload }))
}
</script>
