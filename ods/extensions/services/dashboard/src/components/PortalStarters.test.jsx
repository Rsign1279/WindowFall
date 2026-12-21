import { fireEvent, render, screen } from '@testing-library/react'
import { expect, it, vi } from 'vitest'
import PortalStarters from './PortalStarters'

it('hands over the start of a sentence and leaves sending to the owner', () => {
  const onChoose = vi.fn()
  render(<PortalStarters onChoose={onChoose} />)
  fireEvent.click(screen.getByRole('button', { name: /Plan a project/ }))
  expect(onChoose).toHaveBeenCalledWith('Make a step-by-step plan to ')
})

it('waits until Portal is available', () => {
  render(<PortalStarters disabled onChoose={() => {}} />)
  screen.getAllByRole('button').forEach(button => expect(button).toBeDisabled())
})
