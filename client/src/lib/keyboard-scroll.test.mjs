import assert from 'node:assert/strict'
import test from 'node:test'
import { createRetargetableScroller, getRevealTarget } from './keyboard-scroll.js'

test('连续更新目标时只保留一个平滑动画，并持续追赶最新目标', () => {
  const frames = []
  const element = { scrollTop: 0 }
  const scroller = createRetargetableScroller(
    () => element,
    {
      requestFrame: (callback) => {
        frames.push(callback)
        return frames.length
      },
      cancelFrame: () => {}
    }
  )

  scroller.scrollTo(80, { responseMs: 120 })
  scroller.scrollTo(160, { responseMs: 70 })

  assert.equal(frames.length, 1)
  frames.shift()(0)
  frames.shift()(16)

  assert.ok(element.scrollTop > 0)
  assert.ok(element.scrollTop < 160)
  assert.equal(scroller.target, 160)
})

test('上下导航共用同一可视安全区，完整显示项目并保留项目间隙', () => {
  assert.equal(getRevealTarget({ top: 96, height: 40, scrollTop: 100, viewportHeight: 80, inset: 4 }), 92)
  assert.equal(getRevealTarget({ top: 160, height: 40, scrollTop: 100, viewportHeight: 80, inset: 4 }), 124)
  assert.equal(getRevealTarget({ top: 120, height: 40, scrollTop: 100, viewportHeight: 80, inset: 4 }), null)
})
