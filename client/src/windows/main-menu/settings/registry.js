import { clipboardDetail } from '@/lib/icons/boxicons'
import infoLine from '@iconify-icons/mingcute/information-line'
import keyboardLine from '@iconify-icons/mingcute/keyboard-line'
import messageLine from '@iconify-icons/mingcute/message-3-line'
import paintLine from '@iconify-icons/mingcute/palette-line'
import serverLine from '@iconify-icons/mingcute/server-2-line'
import toolsLine from '@iconify-icons/mingcute/tool-line'
import AllDataPage from '../components/AllDataPage.vue'
import StaticInfoPage from '../components/StaticInfoPage.vue'

const option = (value, label, description) => ({ value, label, description })

export const settingsPages = [
  {
    id: 'general',
    group: 'settings',
    groupLabel: '设置',
    label: '通用',
    icon: toolsLine,
    kind: 'schema',
    title: '通用',
    description: '程序运行与基础行为。',
    sections: [
      {
        id: 'clipboard-capture',
        title: '剪贴板',
        fields: [
          {
            key: 'general.clipboardListenerEnabled', label: '启用剪切板监听', description: '记录系统剪切板变化。', control: 'switch', defaultValue: true
          },
          {
            key: 'general.maxHistory', label: '最大历史数量', description: '最多保留多少条剪切板历史。', control: 'number', defaultValue: 500, min: 50, max: 5000, step: 50, suffix: '条', range: true
          }
        ]
      },
      {
        id: 'system',
        title: '系统',
        fields: [
          { key: 'general.autoStart', label: '开机自启动', description: 'Windows 登录后自动启动程序。', control: 'switch', defaultValue: false },
          { key: 'general.closeToTray', label: '关闭到托盘', description: '点击关闭按钮时只隐藏到托盘。', control: 'switch', defaultValue: false },
          { key: 'general.startMinimized', label: '启动后最小化', description: '启动程序后默认进入托盘。', control: 'switch', defaultValue: false },
          { key: 'general.autoUpdate', label: '自动检查更新', description: '在后台检查可用的新版本。', control: 'switch', defaultValue: false }
        ]
      },
      {
        id: 'diagnostics',
        title: '显示与诊断',
        fields: [
          {
            key: 'general.locale', label: '应用语言', description: '界面显示语言。', control: 'select', defaultValue: 'zh-CN',
            options: [option('zh-CN', '简体中文'), option('en-US', 'English')]
          },
          {
            key: 'general.logLevel', label: '日志级别', description: '决定记录诊断信息的详细程度。', control: 'select', defaultValue: 'normal',
            options: [option('normal', '普通'), option('debug', '调试'), option('verbose', '详细')]
          }
        ]
      }
    ]
  },
  {
    id: 'personalization',
    group: 'settings',
    label: '个性化',
    icon: paintLine,
    kind: 'schema',
    title: '个性化',
    description: '调整界面的呈现方式。',
    sections: [
      {
        id: 'appearance',
        title: '外观',
        fields: [
          {
            key: 'appearance.textFontFamily', label: '界面字体', description: '未安装时自动使用系统回退字体。', control: 'select', defaultValue: 'Microsoft YaHei UI',
            options: [option('Microsoft YaHei UI', '微软雅黑 UI'), option('Segoe UI', 'Segoe UI'), option('Microsoft YaHei', '微软雅黑')]
          },
          {
            key: 'appearance.theme', label: '主题', description: '选择界面明暗外观。', control: 'select', defaultValue: 'light',
            options: [option('light', '浅色'), option('dark', '深色'), option('system', '跟随系统')]
          }
        ]
      }
    ]
  },
  {
    id: 'shortcuts', group: 'settings', label: '快捷键', icon: keyboardLine, kind: 'custom', title: '快捷键',
    component: StaticInfoPage, pageProps: { description: '快捷键录入、冲突检测与全局注册将使用独立页面实现。' }
  },
  {
    id: 'clipboard', group: 'settings', label: '剪切板', icon: clipboardDetail, kind: 'schema', title: '剪切板',
    description: '剪切板窗口与内容操作行为。',
    sections: [
      {
        id: 'window-behavior', title: '窗口行为', fields: [
          { key: 'clipboard.hideOnFocusLoss', label: '失焦时隐藏剪切板', description: '焦点移到其他应用后自动收起剪切板窗口。', control: 'switch', defaultValue: true },
          {
            key: 'clipboard.searchProvider', label: '网页搜索', description: '未配置时使用 Bing。', control: 'select', defaultValue: 'bing',
            options: [option('bing', 'Bing'), option('google', 'Google')]
          }
        ]
      }
    ]
  },
  {
    id: 'all-data', group: 'data', groupLabel: '数据', label: '全部数据', icon: serverLine, kind: 'custom', title: '全部数据', component: AllDataPage
  },
  {
    id: 'data-management', group: 'data', label: '数据管理', icon: toolsLine, kind: 'custom', title: '数据管理',
    component: StaticInfoPage, pageProps: { description: '导入、导出、清理与存储统计将使用独立页面实现。' }
  },
  {
    id: 'feedback', group: 'support', groupLabel: '支持', label: '反馈', icon: messageLine, kind: 'custom', title: '反馈',
    component: StaticInfoPage, pageProps: { description: '问题反馈、诊断日志导出与外部反馈入口将使用独立页面实现。' }
  },
  {
    id: 'about', group: 'support', label: '关于', icon: infoLine, kind: 'custom', title: '关于',
    component: StaticInfoPage, pageProps: { description: '版本信息、许可证与更新状态将使用独立页面实现。' }
  }
]

export const settingsMenuGroups = settingsPages.reduce((groups, page) => {
  let group = groups.find((entry) => entry.id === page.group)
  if (!group) {
    group = { id: page.group, label: page.groupLabel, items: [] }
    groups.push(group)
  }
  group.items.push(page)
  return groups
}, [])
