import { expect, it } from 'vitest'
import { ease, followTime, haloTarget } from './cursorMotion'

const run = (from, to, hz, seconds, time) => {
  let state = { x: from }
  for (let frame = 0; frame < hz * seconds; frame++) state = ease(state, { x: to }, 1 / hz, time).next
  return state.x
}

it('feels the same on 60 Hz and 240 Hz displays', () => {
  const time = followTime(45)
  expect(run(0, 500, 60, 0.1, time)).toBeCloseTo(run(0, 500, 240, 0.1, time), 0)
})

it('arrives and then reports that nothing is left to draw', () => {
  expect(run(0, 500, 60, 1.5, followTime(100))).toBe(500)
  expect(ease({ x: 500 }, { x: 500 }, 1 / 60, 0.07)).toEqual({ next: { x: 500 }, settled: true })
})

it('jumps straight to the pointer when smoothness is off', () => {
  expect(followTime(0)).toBe(0)
  expect(ease({ x: 0 }, { x: 300 }, 1 / 60, followTime(0)).next).toEqual({ x: 300 })
})

it('wraps small controls and stays round over large ones', () => {
  const button = { left: 100, top: 100, width: 80, height: 32, radius: 8 }
  expect(haloTarget({ x: 140, y: 116, size: 1, control: button })).toEqual({ x: 140, y: 116, width: 88, height: 40, radius: 12 })
  const card = { left: 0, top: 0, width: 600, height: 200, radius: 16 }
  const halo = haloTarget({ x: 50, y: 60, size: 1, control: card })
  expect(halo).toMatchObject({ x: 50, y: 60 })
  expect(halo.width).toBe(halo.height)
})

it('never leans further than three pixels from the control', () => {
  const control = { left: 0, top: 0, width: 100, height: 40, radius: 0 }
  const { x, y } = haloTarget({ x: 100, y: 40, size: 1, control })
  expect([x, y]).toEqual([53, 23])
})
