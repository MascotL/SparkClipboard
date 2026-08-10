import { nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { desktopCommunication } from '@/communication/desktop'

// Measures only the visible menu panel. Rust owns the transparent shadow margin,
// the native outer size, and final work-area placement.
export const usePopupMenuLayout = (menu, panelRef) => {
  const active = ref(false)
  let observer
  let frame = 0
  let lastLayout = ''

  const sync = async () => {
    await nextTick()
    const rect = panelRef.value?.getBoundingClientRect?.()
    if (!active.value || !rect?.width || !rect?.height) return

    const layout = `${Math.ceil(rect.width)}:${Math.ceil(rect.height)}:${window.devicePixelRatio || 1}`
    if (layout === lastLayout) return
    lastLayout = layout

    try {
      await desktopCommunication.popup.syncLayout({
        menu,
        contentWidth: rect.width,
        contentHeight: rect.height,
        scaleFactor: window.devicePixelRatio || 1
      })
    } catch {
      // Standalone Vite preview does not have the native popup host.
    }
  }

  const scheduleSync = () => {
    if (frame) return
    frame = window.requestAnimationFrame(() => {
      frame = 0
      void sync()
    })
  }

  const activate = () => {
    active.value = true
    lastLayout = ''
    scheduleSync()
  }

  onMounted(() => {
    observer = new ResizeObserver(scheduleSync)
    if (panelRef.value) observer.observe(panelRef.value)
  })

  onBeforeUnmount(() => {
    observer?.disconnect()
    if (frame) window.cancelAnimationFrame(frame)
  })

  return { activate, scheduleSync }
}
