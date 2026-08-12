const localSvgModules = import.meta.glob('./assets/emoji/**/*.svg', {
  eager: true,
  import: 'default',
  query: '?raw'
})

const iconCache = new Map()

const readSvgAttribute = (attributes, name) =>
  attributes.match(new RegExp(`${name}="([^"]*)"`, 'i'))?.[1] ?? null

const parseSvgIcon = (svg) => {
  const root = svg.match(/^<svg\b([^>]*)>/i)
  if (!root) throw new Error('Invalid local character SVG')

  const viewBox = readSvgAttribute(root[1], 'viewBox')?.split(/\s+/).map(Number)
  const body = svg.slice(root[0].length).replace(/<\/svg>\s*$/i, '')

  return {
    viewBox: viewBox ?? [0, 0, 24, 24],
    width: viewBox?.[2] ?? 24,
    height: viewBox?.[3] ?? 24,
    body
  }
}

const formatNumber = (value) => Number(value.toFixed(4))

const transformIconBody = (icon, scale = 1, strokeScale = 1, scaleX = null, scaleY = null) => {
  const normalizedScale = Number.isFinite(scale) && scale > 0 ? scale : 1
  const normalizedStrokeScale = Number.isFinite(strokeScale) && strokeScale > 0 ? strokeScale : 1
  const normalizedScaleX = Number.isFinite(scaleX) && scaleX > 0 ? scaleX : normalizedScale
  const normalizedScaleY = Number.isFinite(scaleY) && scaleY > 0 ? scaleY : normalizedScale
  const [originX, originY, width, height] = icon.viewBox
  const centerX = width / 2
  const centerY = height / 2
  const hasScaleTransform = normalizedScaleX !== 1 || normalizedScaleY !== 1
  const hasOriginTransform = originX !== 0 || originY !== 0
  const transformParts = []

  if (hasScaleTransform) {
    transformParts.push(
      `translate(${formatNumber(centerX)} ${formatNumber(centerY)})`,
      `scale(${formatNumber(normalizedScaleX)} ${formatNumber(normalizedScaleY)})`,
      `translate(${formatNumber(-centerX)} ${formatNumber(-centerY)})`
    )
  }
  if (hasOriginTransform) {
    transformParts.push(`translate(${formatNumber(-originX)} ${formatNumber(-originY)})`)
  }

  const transform = transformParts.length === 0
    ? ''
    : ` transform="${transformParts.join(' ')}"`
  const body = transform ? `<g${transform}>${icon.body}</g>` : icon.body
  const strokedBody = normalizedStrokeScale === 1
    ? body
    : body.replace(/stroke-width=(['"])([\d.]+)\1/gi, (_, quote, value) =>
      `stroke-width=${quote}${formatNumber(Number(value) * normalizedStrokeScale)}${quote}`
    )

  return {
    width: icon.width,
    height: icon.height,
    body: strokedBody
  }
}

const localIcons = Object.fromEntries(
  Object.entries(localSvgModules).map(([path, svg]) => [path, parseSvgIcon(svg)])
)

export const loadCharacterIcon = async (iconPath, options = {}) => {
  if (!iconPath) return null
  const cacheKey = `${iconPath}:${options.scale ?? 1}:${options.strokeScale ?? 1}:${options.scaleX ?? 1}:${options.scaleY ?? 1}`
  if (iconCache.has(cacheKey)) return iconCache.get(cacheKey)

  const icon = localIcons[iconPath]
  if (!icon) {
    throw new Error(`Local character SVG is not available: ${iconPath}`)
  }

  const transformedIcon = transformIconBody(
    icon,
    options.scale,
    options.strokeScale,
    options.scaleX,
    options.scaleY
  )
  iconCache.set(cacheKey, transformedIcon)
  return transformedIcon
}

export const loadCharacterIcons = async (iconConfigs) => {
  const configs = iconConfigs
    .filter(Boolean)
    .map((config) => typeof config === 'string' ? { path: config } : config)
  const uniqueConfigs = [...new Map(
    configs
      .filter((config) => config.path)
      .map((config) => [`${config.path}:${config.scale ?? 1}:${config.strokeScale ?? 1}:${config.scaleX ?? 1}:${config.scaleY ?? 1}`, config])
  ).values()]
  const entries = await Promise.all(uniqueConfigs.map(async (config) => {
    const { path: iconPath, key = iconPath, ...options } = config
    try {
      return [key, await loadCharacterIcon(iconPath, options)]
    } catch (error) {
      console.warn('[SparkClipboard] local character SVG failed to load', {
        iconPath,
        message: error?.message
      })
      return [key, null]
    }
  }))

  return Object.fromEntries(entries.filter(([, icon]) => icon))
}
