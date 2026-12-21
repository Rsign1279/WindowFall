import { afterEach, expect, it, vi } from 'vitest'
import { cursorPreference, DEFAULT_CURSOR, normalizeCursor } from './cursorPreferences'
import { accentPreference, applyAccent } from './accent'
import { createStoredPreference } from './storedPreference'

afterEach(() => { vi.restoreAllMocks(); localStorage.clear(); document.documentElement.removeAttribute('data-accent') })

it('replaces anything invalid with a safe value', () => {
  expect(normalizeCursor(null)).toEqual(DEFAULT_CURSOR)
  expect(normalizeCursor('broken')).toEqual(DEFAULT_CURSOR)
  const cursor = normalizeCursor({ style: 'url(x)', color: 'red', customColor: 'red;}', size: 99, smoothness: -5, snap: 'yes' })
  expect(cursor).toMatchObject({ style: DEFAULT_CURSOR.style, color: DEFAULT_CURSOR.color, customColor: DEFAULT_CURSOR.customColor, snap: DEFAULT_CURSOR.snap })
  expect(cursor.size).toBeLessThanOrEqual(3)
  expect(cursor.smoothness).toBe(0)
})

it('survives a damaged saved entry', () => {
  localStorage.setItem('ods-cursor', '{not json')
  expect(cursorPreference.read()).toEqual(DEFAULT_CURSOR)
})

it('keeps a choice for this page when the browser refuses storage', () => {
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new DOMException('blocked') })
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new DOMException('blocked') })
  const preference = createStoredPreference('blocked-test', value => value ?? 'default')
  expect(preference.read()).toBe('default')
  preference.write('chosen')
  expect(preference.read()).toBe('chosen')
})

it('applies a saved accent and ignores unknown ones', () => {
  accentPreference.write('mint')
  applyAccent()
  expect(document.documentElement).toHaveAttribute('data-accent', 'mint')
  localStorage.setItem('ods-accent', '"hotdog"')
  expect(accentPreference.read()).toBe('sky')
})
