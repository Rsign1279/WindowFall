import {render} from '@testing-library/react'
import {it,expect} from 'vitest'
import {Cpu} from 'lucide-react'
import MetalMetricIcon from './MetalMetricIcon'
it('keeps the icon paths, inherits the text color and stays out of the accessibility tree', () => {
  const {container} = render(<MetalMetricIcon icon={Cpu} size={20} className="extra"/>)
  const icon = container.querySelector('svg')
  expect(icon.querySelector('path')).not.toBeNull()
  expect(icon).toHaveAttribute('stroke','currentColor')
  expect(icon).toHaveAttribute('width','20')
  expect(icon).toHaveAttribute('aria-hidden','true')
  expect(icon).toHaveClass('dashboard-metal-icon','extra')
})
it('never runs an endless animation, so an idle dashboard lets the GPU rest', () => {
  const {container} = render(<MetalMetricIcon icon={Cpu}/>)
  expect(container.querySelector('animateTransform,animate')).toBeNull()
})
