import { createStoredPreference } from './storedPreference'

export const CURSOR_STYLES = [
  { id: 'arrow', name: 'Arrow', hint: 'A drawn pointer with a halo' },
  { id: 'dot', name: 'Dot', hint: 'A small dot inside a ring' },
  { id: 'light', name: 'Light', hint: 'A dot that lights up the page' },
  { id: 'system', name: 'Windows', hint: 'Your own pointer plus the halo' },
]
export const CURSOR_COLORS = [
  { id: 'accent', name: 'Accent' },
  { id: 'white', name: 'White' },
  { id: 'custom', name: 'Custom' },
]
export const CURSOR_RANGES = {
  size: { min: 0.75, max: 2, step: 0.05 },
  smoothness: { min: 0, max: 100, step: 5 },
}
export const DEFAULT_CURSOR = {
  enabled: true,
  style: 'arrow',
  color: 'accent',
  customColor: '#8fc0ff',
  size: 1,
  smoothness: 45,
  snap: true,
  ripple: true,
  trail: false,
}

const oneOf = (value, options, fallback) => options.some(option => option.id === value) ? value : fallback
const bool = (value, fallback) => typeof value === 'boolean' ? value : fallback
const within = (value, { min, max }, fallback) => Number.isFinite(value) ? Math.min(max, Math.max(min, value)) : fallback

export function normalizeCursor(stored) {
  const from = stored && typeof stored === 'object' ? stored : {}
  return {
    enabled: bool(from.enabled, DEFAULT_CURSOR.enabled),
    style: oneOf(from.style, CURSOR_STYLES, DEFAULT_CURSOR.style),
    color: oneOf(from.color, CURSOR_COLORS, DEFAULT_CURSOR.color),
    customColor: /^#[0-9a-f]{6}$/i.test(from.customColor) ? from.customColor : DEFAULT_CURSOR.customColor,
    size: within(from.size, CURSOR_RANGES.size, DEFAULT_CURSOR.size),
    smoothness: within(from.smoothness, CURSOR_RANGES.smoothness, DEFAULT_CURSOR.smoothness),
    snap: bool(from.snap, DEFAULT_CURSOR.snap),
    ripple: bool(from.ripple, DEFAULT_CURSOR.ripple),
    trail: bool(from.trail, DEFAULT_CURSOR.trail),
  }
}

export const cursorPreference = createStoredPreference('ods-cursor', normalizeCursor)
