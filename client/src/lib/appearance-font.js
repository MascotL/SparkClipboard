import { appearanceCommunication, DEFAULT_TEXT_FONT_FAMILY } from '@/communication/appearance'

export const applyTextFontFamily = (fontFamily, root = document.documentElement) => {
  const value = typeof fontFamily === 'string' && fontFamily.trim()
    ? fontFamily.trim()
    : DEFAULT_TEXT_FONT_FAMILY
  // JSON 字符串是合法 CSS string token，避免配置值意外改变 CSS 变量结构。
  root.style.setProperty('--user-text-font', JSON.stringify(value))
  return value
}

export const loadAppearanceTextFont = async () => {
  try {
    const { fontFamily } = await appearanceCommunication.getTextFont()
    return applyTextFontFamily(fontFamily)
  } catch {
    // 通信暂不可用时保持 CSS 默认字体，不能影响窗口启动。
    return applyTextFontFamily(DEFAULT_TEXT_FONT_FAMILY)
  }
}
