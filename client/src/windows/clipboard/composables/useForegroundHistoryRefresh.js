// 前台历史刷新协调器：事件负责及时性，串行轮询负责事件漏达后的最终一致性。
// 它只接收前端语义回调，不认识 Tauri、Pipe 或 Worker DTO。
export const useForegroundHistoryRefresh = ({
  refresh,
  isEligible,
  intervalMs = 1000,
  eventDebounceMs = 150
} = {}) => {
  let pollTimer = 0
  let eventTimer = 0
  let inFlight = null
  let pending = false
  let disposed = false

  const clearPoll = () => {
    if (pollTimer) window.clearTimeout(pollTimer)
    pollTimer = 0
  }

  const canRefresh = () => !disposed && typeof refresh === 'function' && Boolean(isEligible?.())

  const schedule = () => {
    clearPoll()
    if (!canRefresh()) return
    pollTimer = window.setTimeout(() => {
      pollTimer = 0
      void run()
    }, intervalMs)
  }

  const run = async () => {
    if (!canRefresh()) {
      clearPoll()
      return
    }
    if (inFlight) {
      pending = true
      return inFlight
    }

    inFlight = Promise.resolve()
      .then(refresh)
      .catch(() => {
        // 调用方保留稳定错误码与旧缓存；调度器永远不因一次失败停止。
      })
      .finally(() => {
        inFlight = null
        if (!canRefresh()) return
        if (pending) {
          pending = false
          void run()
          return
        }
        schedule()
      })
    return inFlight
  }

  const activate = ({ immediate = true } = {}) => {
    clearPoll()
    if (!canRefresh()) return
    if (immediate) void run()
    else schedule()
  }

  const requestEventRefresh = () => {
    if (eventTimer) window.clearTimeout(eventTimer)
    eventTimer = window.setTimeout(() => {
      eventTimer = 0
      void run()
    }, eventDebounceMs)
  }

  const dispose = () => {
    disposed = true
    clearPoll()
    if (eventTimer) window.clearTimeout(eventTimer)
    eventTimer = 0
  }

  return { activate, requestEventRefresh, run, dispose }
}
