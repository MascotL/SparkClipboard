import closeLine from '@iconify-icons/mingcute/close-line'
import { clipboardDetail } from '@/lib/icons/boxicons'
import copyLine from '@iconify-icons/mingcute/copy-2-line'
import deleteLine from '@iconify-icons/mingcute/delete-2-line'
import exitLine from '@iconify-icons/mingcute/exit-line'
import linkLine from '@iconify-icons/mingcute/link-line'
import listCheckLine from '@iconify-icons/mingcute/list-check-2-line'
import menuLine from '@iconify-icons/mingcute/menu-line'
import pasterLine from '@iconify-icons/mingcute/paster-line'
import pinLine from '@iconify-icons/mingcute/pin-line'
import pinOffLine from '@iconify-icons/mingcute/pin-2-line'
import refreshLine from '@iconify-icons/mingcute/refresh-2-line'
import searchLine from '@iconify-icons/mingcute/search-line'
import starLine from '@iconify-icons/mingcute/star-line'

const item = (id, label, icon, options = {}) => ({ type: 'item', id, label, icon, ...options })
const separator = (id) => ({ type: 'separator', id })

// These builders are the registration point for future contextual commands.
// A caller only renders the returned entries, so visibility and measured size stay in sync.
export const buildClipboardContextMenu = (target) => [
  item('paste', '粘贴', pasterLine, { disabled: !target?.capabilities?.canPaste }),
  item('copy', '复制', copyLine, { disabled: !target?.capabilities?.canCopyAsPlainText }),
  separator('primary-divider'),
  item('pin', target?.pinned ? '取消置顶' : '置顶', target?.pinned ? pinOffLine : pinLine),
  item('favorite', target?.favorite ? '取消收藏' : '收藏', starLine),
  item('multi-select', '多选', listCheckLine),
  ...(target?.capabilities?.canOpenLink
    ? [item('open-link', '打开链接', linkLine)]
    : target?.capabilities?.canSearchWeb
      ? [item('search', '搜索', searchLine)]
      : []),
  separator('danger-divider'),
  item('delete', '删除', deleteLine, { destructive: true }),
  item('clear-clipboard', '清空剪切板', closeLine, { destructive: true })
]

export const buildTrayMenu = (clipboardCount) => [
  item('main-menu', '主菜单', menuLine),
  item('clipboard', '剪切板', clipboardDetail),
  separator('clipboard-divider'),
  item('clipboard-count', `共${clipboardCount}条数据`, listCheckLine, { disabled: true }),
  item('clear-clipboard', '清空剪切板', closeLine),
  separator('system-divider'),
  item('restart', '重启', refreshLine),
  item('exit', '退出', exitLine, { destructive: true })
]
