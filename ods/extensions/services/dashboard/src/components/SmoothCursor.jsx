import { useEffect, useRef, useState } from 'react'
import { cursorPreference } from '../lib/cursorPreferences'
import { ease, followTime, haloTarget } from '../lib/cursorMotion'
import './smooth-cursor.css'

const CONTROLS = 'a[href],button,summary,select,label,[role=button],[role=tab],[role=option],[role=menuitem],input:is([type=checkbox],[type=radio],[type=button],[type=submit],[type=range],[type=color])'
const UNAVAILABLE = ':disabled,[aria-disabled=true]'
const TRAIL_LENGTH = 7
const REQUIREMENTS = ['(hover: hover) and (pointer: fine)', '(prefers-reduced-motion: no-preference)', '(forced-colors: none)']

/** False on touch screens, with reduced motion and in Windows contrast themes. */
export function useCursorSupported() {
  const [supported, setSupported] = useState(() => REQUIREMENTS.every(query => window.matchMedia?.(query).matches))
  useEffect(() => {
    if (!window.matchMedia) return
    const queries = REQUIREMENTS.map(query => window.matchMedia(query))
    const update = () => setSupported(queries.every(query => query.matches))
    update()
    queries.forEach(query => query.addEventListener?.('change', update))
    return () => queries.forEach(query => query.removeEventListener?.('change', update))
  }, [])
  return supported
}

export default function SmoothCursor() {
  const preferences = cursorPreference.use()
  const supported = useCursorSupported()
  return preferences.enabled && supported ? <CursorLayer preferences={preferences} /> : null
}

function CursorLayer({ preferences }) {
  const layer = useRef(null)
  const pointer = useRef(null)
  const halo = useRef(null)
  const trail = useRef(null)
  const { style, size, smoothness, snap, ripple } = preferences

  useEffect(() => {
    const root = document.documentElement
    const element = layer.current
    const time = followTime(smoothness)
    const position = { x: 0, y: 0 }
    let current = null
    let control = null
    let pressed = false
    let visible = false
    let frame = 0
    let last = 0
    let topHost = null
    const dots = Array.from(trail.current?.children ?? [], node => ({ node, x: 0, y: 0 }))

    function controlBox() {
      if (!control) return null
      if (!control.isConnected) { control = null; return null }
      if (!snap) return { width: Infinity, height: Infinity }
      const { left, top, width, height } = control.getBoundingClientRect()
      return { left, top, width, height, radius: parseFloat(window.getComputedStyle(control).borderTopLeftRadius) || 0 }
    }

    function paint(now) {
      const dt = Math.min(0.05, last ? (now - last) / 1000 : 1 / 60)
      last = now
      const target = haloTarget({ ...position, size, control: controlBox(), pressed })
      const step = ease(current ?? target, target, dt, time)
      current = step.next
      const node = halo.current
      node.style.transform = `translate3d(${current.x - current.width / 2}px,${current.y - current.height / 2}px,0)`
      node.style.width = `${current.width}px`
      node.style.height = `${current.height}px`
      node.style.borderRadius = `${current.radius}px`
      let settled = step.settled
      let lead = position
      for (const dot of dots) {
        const follow = ease({ x: dot.x, y: dot.y }, { x: lead.x, y: lead.y }, dt, 0.018)
        Object.assign(dot, follow.next)
        dot.node.style.transform = `translate3d(${dot.x}px,${dot.y}px,0)`
        settled &&= follow.settled
        lead = dot
      }
      // Nothing left to move: stop drawing entirely until the next event.
      if (settled) { frame = 0; last = 0 } else frame = requestAnimationFrame(paint)
    }
    const wake = () => { if (!frame) frame = requestAnimationFrame(paint) }

    function show(next) {
      if (visible === next) return
      visible = next
      element.toggleAttribute('data-visible', next)
      if (next) { current = null; dots.forEach(dot => Object.assign(dot, position)) }
    }

    // Dialogs open in the browser's top layer, above any z-index. Raising this
    // layer again when the pointer enters one keeps the cursor in front.
    function raise(target) {
      const host = target.closest?.('dialog[open],[popover]') ?? document.fullscreenElement
      if (host === topHost && element.matches(':popover-open')) return
      topHost = host
      if (element.matches(':popover-open')) element.hidePopover()
      element.showPopover()
    }

    function inspect(target) {
      if (!(target instanceof window.Element)) return
      if (element.showPopover) raise(target)
      const found = target.closest(CONTROLS)
      control = found && !found.matches(UNAVAILABLE) ? found : null
      element.toggleAttribute('data-over-control', Boolean(control))
      // The stylesheet decides where the browser's own cursor stays (text
      // fields, resize handles, embedded pages). Never draw a second one there.
      element.toggleAttribute('data-native', style !== 'system' && window.getComputedStyle(target).cursor !== 'none')
      wake()
    }

    function move(event) {
      if (event.pointerType !== 'mouse') { leave(); return }
      position.x = event.clientX
      position.y = event.clientY
      // The tip is placed at once, never eased, so clicks land where it points.
      pointer.current.style.transform = `translate3d(${position.x}px,${position.y}px,0)`
      if (!visible) {
        if (style !== 'system') root.setAttribute('data-smooth-cursor', '')
        show(true)
        inspect(event.target)
      }
      wake()
    }
    function leave() {
      show(false)
      root.removeAttribute('data-smooth-cursor')
    }
    function press(event) {
      if (event.pointerType !== 'mouse') { leave(); return }
      pressed = true
      wake()
      if (!ripple || element.hasAttribute('data-native')) return
      const ring = document.createElement('i')
      ring.className = 'smooth-cursor-ripple'
      ring.style.left = `${position.x}px`
      ring.style.top = `${position.y}px`
      ring.addEventListener('animationend', () => ring.remove(), { once: true })
      element.append(ring)
    }
    const release = () => { pressed = false; wake() }
    const over = event => { if (visible) inspect(event.target) }
    const out = event => { if (!event.relatedTarget) leave() }

    const options = { passive: true, capture: true }
    const listeners = [
      ['pointermove', move], ['pointerover', over], ['pointerdown', press], ['pointerup', release],
      ['pointercancel', release], ['pointerout', out], ['scroll', wake], ['blur', release],
    ]
    listeners.forEach(([name, handler]) => window.addEventListener(name, handler, options))
    return () => {
      listeners.forEach(([name, handler]) => window.removeEventListener(name, handler, options))
      cancelAnimationFrame(frame)
      root.removeAttribute('data-smooth-cursor')
      element.querySelectorAll('.smooth-cursor-ripple').forEach(node => node.remove())
    }
  }, [style, size, smoothness, snap, ripple, preferences.trail])

  return <div ref={layer} className="smooth-cursor" popover="manual" aria-hidden="true" data-style={style} data-color={preferences.color}
    style={{ '--cursor-size': size, '--cursor-custom': preferences.customColor }}>
    {preferences.trail && <div ref={trail} className="smooth-cursor-trail">{Array.from({ length: TRAIL_LENGTH }, (_, index) => <i key={index} style={{ '--step': index }} />)}</div>}
    <div ref={halo} className="smooth-cursor-halo" />
    <div ref={pointer} className="smooth-cursor-pointer">
      {style === 'arrow' && <CursorArrow />}
      {(style === 'dot' || style === 'light') && <i className="smooth-cursor-dot" />}
    </div>
  </div>
}

export function CursorArrow() {
  return <svg className="smooth-cursor-arrow" viewBox="0 0 24 24" width="24" height="24" aria-hidden="true"><path d="M1.5 1.5v15.2l4.3-3.6 2.9 6.6 3-1.3-2.9-6.5 5.6-.5Z" /></svg>
}
