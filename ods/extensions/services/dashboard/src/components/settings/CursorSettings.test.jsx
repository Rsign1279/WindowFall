import { fireEvent, render, screen } from '@testing-library/react'
import { beforeEach, expect, it } from 'vitest'
import CursorSettings from './CursorSettings'
import AccentPicker from './AccentPicker'
import { cursorPreference, DEFAULT_CURSOR } from '../../lib/cursorPreferences'

beforeEach(() => { localStorage.clear(); cursorPreference.write(DEFAULT_CURSOR) })
const saved = () => JSON.parse(localStorage.getItem('ods-cursor'))

it('saves every choice', () => {
  render(<CursorSettings />)
  fireEvent.click(screen.getByRole('radio', { name: /^Light/ }))
  fireEvent.click(screen.getByRole('radio', { name: 'Custom' }))
  fireEvent.change(screen.getByLabelText('Custom cursor color'), { target: { value: '#ff8800' } })
  fireEvent.change(screen.getByRole('slider', { name: 'Smoothness' }), { target: { value: '0' } })
  fireEvent.click(screen.getByRole('switch', { name: /Trail/ }))
  expect(saved()).toMatchObject({ style: 'light', color: 'custom', customColor: '#ff8800', smoothness: 0, trail: true })
  expect(screen.getByRole('slider', { name: 'Smoothness' })).toHaveAttribute('aria-valuetext', 'Off')
})

it('turns the other choices off with the main switch, and resets', () => {
  render(<CursorSettings />)
  const reset = screen.getByRole('button', { name: 'Reset' })
  expect(reset).toBeDisabled()
  fireEvent.click(screen.getByRole('switch', { name: /Use the smooth cursor/ }))
  expect(screen.getByRole('slider', { name: 'Size' })).toBeDisabled()
  fireEvent.click(reset)
  expect(saved()).toEqual(DEFAULT_CURSOR)
  expect(screen.getByRole('slider', { name: 'Size' })).toBeEnabled()
})

it('explains itself when the device keeps the normal pointer', () => {
  render(<CursorSettings />)
  expect(screen.getByRole('status')).toHaveTextContent(/normal pointer is in use/)
})

it('changes the accent of the whole app', () => {
  render(<AccentPicker />)
  fireEvent.click(screen.getByRole('radio', { name: 'Rose' }))
  expect(document.documentElement).toHaveAttribute('data-accent', 'rose')
  expect(localStorage.getItem('ods-accent')).toBe('"rose"')
})
