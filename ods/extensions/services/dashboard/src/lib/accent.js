import { createStoredPreference } from './storedPreference'

// Values live in tokens.css. public/theme-init.js applies the saved choice
// before first paint and must list the same ids.
export const ACCENTS = [
  { id: 'sky', name: 'Sky' },
  { id: 'violet', name: 'Violet' },
  { id: 'mint', name: 'Mint' },
  { id: 'amber', name: 'Amber' },
  { id: 'rose', name: 'Rose' },
  { id: 'graphite', name: 'Graphite' },
]

const ids = ACCENTS.map(accent => accent.id)

export const accentPreference = createStoredPreference('ods-accent', stored => ids.includes(stored) ? stored : 'sky')

export function applyAccent(id = accentPreference.read()) {
  document.documentElement.setAttribute('data-accent', id)
}
