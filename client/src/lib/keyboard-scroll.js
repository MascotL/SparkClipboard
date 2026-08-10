export const getRevealTarget = ({ top, height, scrollTop, viewportHeight, inset }) => {
  const bottom = top + height
  const safeTop = scrollTop + inset
  const safeBottom = scrollTop + viewportHeight - inset

  if (top < safeTop) return Math.max(0, top - inset)
  if (bottom > safeBottom) return Math.max(0, bottom - viewportHeight + inset)
  return null
}

export const createRetargetableScroller = (
  getElement,
  {
    requestFrame = window.requestAnimationFrame.bind(window),
    cancelFrame = window.cancelAnimationFrame.bind(window)
  } = {}
) => {
  let frameId = 0
  let target = null
  let responseMs = 120
  let previousTimestamp = null

  const step = (timestamp) => {
    frameId = 0
    const element = getElement()

    if (!element || target === null) return

    // Re-clamp the requested target against the *current* scroll extent on
    // every frame. Virtual lists grow while loading more items; clamping only
    // at scrollTo() time would leave the animation parked at the old maximum,
    // so the revealed item could stay partially clipped until the next key.
    const maxTarget = Number.isFinite(element.scrollHeight) && Number.isFinite(element.clientHeight)
      ? Math.max(0, element.scrollHeight - element.clientHeight)
      : Number.POSITIVE_INFINITY
    const currentTarget = Math.min(maxTarget, Math.max(0, target))

    if (previousTimestamp === null) {
      previousTimestamp = timestamp
    } else {
      const elapsed = Math.min(64, Math.max(1, timestamp - previousTimestamp))
      previousTimestamp = timestamp
      const distance = currentTarget - element.scrollTop

      if (Math.abs(distance) <= 0.5) {
        // Commit an exact integer offset so focus rings and 1px borders never
        // sit on a sub-pixel edge and get antialiased or clipped away.
        element.scrollTop = Math.round(currentTarget)
        if (Math.abs(currentTarget - target) <= 0.5) {
          // The true target is reachable and reached: the animation is done.
          target = null
          previousTimestamp = null
          return
        }
        // The target is currently clamped by the live scroll extent (e.g. the
        // list is still loading more rows). Keep the requested target and wait
        // for the extent to grow so the reveal gap is reached on the next pass.
        previousTimestamp = null
        frameId = requestFrame(step)
        return
      }

      const progress = 1 - Math.exp(-elapsed / responseMs)
      element.scrollTop += distance * progress
      if (Math.abs(element.scrollTop - currentTarget) <= 0.5) {
        element.scrollTop = Math.round(currentTarget)
        if (Math.abs(currentTarget - target) <= 0.5) {
          target = null
          previousTimestamp = null
          return
        }
        previousTimestamp = null
        frameId = requestFrame(step)
      }
    }

    frameId = requestFrame(step)
  }

  const schedule = () => {
    if (!frameId && target !== null) frameId = requestFrame(step)
  }

  return {
    get target() {
      return target
    },
    scrollTo(nextTarget, { responseMs: nextResponseMs = 120 } = {}) {
      const element = getElement()
      if (!element) return

      // Keep the requested (non-negative) target verbatim; the animation loop
      // re-clamps it against the live scroll extent every frame. Clamping here
      // would throw away the true target when the list grows during a
      // load-more, leaving the revealed item clipped until the next key.
      target = Math.max(0, nextTarget)
      responseMs = Math.max(16, nextResponseMs)
      schedule()
    },
    cancel() {
      if (frameId) cancelFrame(frameId)
      frameId = 0
      target = null
      previousTimestamp = null
    }
  }
}
