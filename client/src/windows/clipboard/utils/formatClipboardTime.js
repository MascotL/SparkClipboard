export const formatClipboardRelativeTime = (value) => {
  if (!value) {
    return ''
  }

  const copiedAt = new Date(value)
  const now = new Date()
  const diff = Math.max(0, now.getTime() - copiedAt.getTime())
  const minute = 60 * 1000
  const hour = 60 * minute
  const day = 24 * hour

  if (diff < minute) {
    return '刚刚'
  }

  if (diff < hour) {
    return `${Math.floor(diff / minute)}分钟前`
  }

  if (copiedAt.toDateString() === now.toDateString()) {
    return `${Math.floor(diff / hour)}小时前`
  }

  const startOfToday = new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime()
  const startOfCopiedDay = new Date(copiedAt.getFullYear(), copiedAt.getMonth(), copiedAt.getDate()).getTime()
  const dayDiff = Math.floor((startOfToday - startOfCopiedDay) / day)

  if (copiedAt.getFullYear() === now.getFullYear() && copiedAt.getMonth() === now.getMonth()) {
    if (dayDiff === 1) {
      return '昨天'
    }

    if (dayDiff === 2) {
      return '前天'
    }

    return `${dayDiff}天前`
  }

  if (copiedAt.getFullYear() === now.getFullYear()) {
    return `${copiedAt.getMonth() + 1}月${copiedAt.getDate()}日`
  }

  return `${copiedAt.getFullYear()}年${copiedAt.getMonth() + 1}月${copiedAt.getDate()}日`
}
