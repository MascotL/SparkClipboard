import { createTauriDesktopTransport } from '../desktop/tauri-transport.js'

export const DEFAULT_TEXT_FONT_FAMILY = 'Microsoft YaHei UI'

const normalizeFontFamily = (fontFamily) => {
  if (typeof fontFamily !== 'string') return DEFAULT_TEXT_FONT_FAMILY
  const value = fontFamily.trim()
  return value && value.length <= 128 && !/[\u0000-\u001F\u007F]/.test(value)
    ? value
    : DEFAULT_TEXT_FONT_FAMILY
}

export const createAppearanceCommunication = ({ transport = createTauriDesktopTransport(), call } = {}) => ({
  async getTextFont () {
    const response = await (call
      ? call('get_appearance_text_font')
      : transport.getAppearanceTextFont())
    return { fontFamily: normalizeFontFamily(response?.fontFamily) }
  },
  async setTextFont (fontFamily) {
    const normalized = normalizeFontFamily(fontFamily)
    const response = await (call
      ? call('set_appearance_text_font', { fontFamily: normalized })
      : transport.setAppearanceTextFont(normalized))
    return { fontFamily: normalizeFontFamily(response?.fontFamily) }
  },
  async resetTextFont () {
    const response = await (call
      ? call('reset_appearance_text_font')
      : transport.resetAppearanceTextFont())
    return { fontFamily: normalizeFontFamily(response?.fontFamily) }
  }
})

export const appearanceCommunication = createAppearanceCommunication()
