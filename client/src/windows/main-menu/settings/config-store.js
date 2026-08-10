import { reactive } from 'vue'
import { settingsPages } from './registry.js'

const settingFields = settingsPages
  .filter((page) => page.kind === 'schema')
  .flatMap((page) => page.sections.flatMap((section) => section.fields))

const initialValues = Object.fromEntries(settingFields.map((field) => [field.key, field.defaultValue]))

// Temporary frontend-only source. The future communication adapter replaces
// hydrate/update while the field keys and UI registry remain unchanged.
export const settingsValues = reactive({ ...initialValues })

export const getSettingValue = (key) => settingsValues[key]

export const setSettingValue = (key, value) => {
  settingsValues[key] = value
}
