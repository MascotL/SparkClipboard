import { ref } from 'vue'

export const createTooltipCoordinator = () => {
  const activeId = ref(null)
  const suspended = ref(false)

  return {
    activeId,
    suspended,
    open(id) {
      if (suspended.value) return
      activeId.value = id
    },
    close(id) {
      if (!id || activeId.value === id) activeId.value = null
    },
    closeAll() {
      activeId.value = null
    },
    suspend() {
      activeId.value = null
      suspended.value = true
    },
    resume() {
      suspended.value = false
    },
    isOpen(id) {
      return !suspended.value && activeId.value === id
    }
  }
}

export const clipboardTooltipCoordinator = createTooltipCoordinator()
