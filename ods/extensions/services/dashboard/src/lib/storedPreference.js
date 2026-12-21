import { useSyncExternalStore } from 'react'

/**
 * One browser preference: saved in localStorage, live in every open tab.
 * normalize() receives whatever was stored (or null) and must always return a
 * valid value, so a damaged entry can never break the interface.
 */
export function createStoredPreference(key, normalize) {
  const listeners = new Set()
  let raw
  let value

  function read() {
    let stored = null
    try { stored = localStorage.getItem(key) } catch { stored = raw ?? null }
    if (value === undefined || stored !== raw) {
      raw = stored
      let parsed = null
      try { parsed = stored === null ? null : JSON.parse(stored) } catch { /* Damaged entry: use defaults. */ }
      value = normalize(parsed)
    }
    return value
  }

  function write(next) {
    const saved = JSON.stringify(normalize(next))
    // Private windows can refuse storage; the choice then lasts for this page.
    try { localStorage.setItem(key, saved) } catch { raw = saved; value = normalize(next) }
    listeners.forEach(listener => listener())
  }

  function subscribe(listener) {
    const sync = event => { if (event.key === null || event.key === key) listener() }
    listeners.add(listener)
    window.addEventListener('storage', sync)
    return () => { listeners.delete(listener); window.removeEventListener('storage', sync) }
  }

  return { read, write, subscribe, use: () => useSyncExternalStore(subscribe, read) }
}
