import { act, fireEvent, render } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import SmoothCursor from './SmoothCursor'
import { cursorPreference, DEFAULT_CURSOR } from '../lib/cursorPreferences'

let frames
let unsupported
const mouse = (type, target, init = {}) => {
  const event = new MouseEvent(type, { bubbles: true, ...init })
  Object.defineProperty(event, 'pointerType', { value: init.pointerType ?? 'mouse' })
  act(() => { target.dispatchEvent(event) })
}
const runFrames = count => { let now = 0; for (let i = 0; i < count && frames.size; i++) { now += 16; const queue = [...frames.values()]; frames.clear(); queue.forEach(callback => callback(now)) } }
const layer = () => document.querySelector('.smooth-cursor')

beforeEach(() => {
  frames = new Map(); unsupported = ''
  let id = 0
  vi.stubGlobal('requestAnimationFrame', callback => { frames.set(++id, callback); return id })
  vi.stubGlobal('cancelAnimationFrame', key => frames.delete(key))
  vi.stubGlobal('matchMedia', query => ({ matches: !(unsupported && query.includes(unsupported)), addEventListener() {}, removeEventListener() {} }))
  cursorPreference.write(DEFAULT_CURSOR)
})
afterEach(() => { vi.unstubAllGlobals(); localStorage.clear() })

it('puts the tip exactly on the pointer before any frame is drawn', () => {
  render(<SmoothCursor />)
  mouse('pointermove', document.body, { clientX: 321, clientY: 87 })
  expect(layer().querySelector('.smooth-cursor-pointer').style.transform).toBe('translate3d(321px,87px,0)')
  expect(document.documentElement).toHaveAttribute('data-smooth-cursor')
})

it('stops drawing once the halo has arrived', () => {
  render(<SmoothCursor />)
  mouse('pointermove', document.body, { clientX: 10, clientY: 10 })
  mouse('pointermove', document.body, { clientX: 700, clientY: 400 })
  runFrames(300)
  expect(frames.size).toBe(0)
})

it('gives the normal pointer back when the mouse leaves, on touch and on unmount', () => {
  const view = render(<SmoothCursor />)
  const root = document.documentElement
  mouse('pointermove', document.body)
  mouse('pointerout', document.body, { relatedTarget: null })
  expect(root).not.toHaveAttribute('data-smooth-cursor')
  mouse('pointermove', document.body)
  mouse('pointerdown', document.body, { pointerType: 'touch' })
  expect(root).not.toHaveAttribute('data-smooth-cursor')
  mouse('pointermove', document.body)
  view.unmount()
  expect(root).not.toHaveAttribute('data-smooth-cursor')
})

it.each(['hover', 'reduced-motion', 'forced-colors'])('stays off when %s is not suitable', feature => {
  unsupported = feature
  render(<SmoothCursor />)
  expect(layer()).toBeNull()
})

it('reacts to settings straight away and never hides the pointer in the Windows style', () => {
  render(<SmoothCursor />)
  act(() => cursorPreference.write({ ...DEFAULT_CURSOR, style: 'system', trail: true }))
  mouse('pointermove', document.body, { clientX: 5, clientY: 5 })
  expect(document.documentElement).not.toHaveAttribute('data-smooth-cursor')
  expect(layer().querySelectorAll('.smooth-cursor-trail > i')).toHaveLength(7)
  act(() => cursorPreference.write({ ...DEFAULT_CURSOR, enabled: false }))
  expect(layer()).toBeNull()
})

it('ripples on click and never takes a click away from the page', () => {
  const onClick = vi.fn()
  render(<><button onClick={onClick}>Go</button><SmoothCursor /></>)
  const button = document.querySelector('button')
  button.style.cursor = 'none'
  mouse('pointermove', button)
  mouse('pointerdown', button)
  expect(layer().querySelectorAll('.smooth-cursor-ripple')).toHaveLength(1)
  fireEvent.click(button)
  expect(onClick).toHaveBeenCalledOnce()
  expect(layer()).toHaveAttribute('aria-hidden', 'true')
})
