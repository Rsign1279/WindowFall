// Pure motion maths for the smooth cursor, separate from the DOM so it can be
// tested. Everything is time based: 60, 144 and 240 Hz displays feel the same.

/** Seconds the halo takes to close about two thirds of the gap to the pointer. */
export const followTime = smoothness => smoothness <= 0 ? 0 : 0.012 + (smoothness / 100) * 0.13

/** Moves every field of `current` toward `target` for `dt` seconds. */
export function ease(current, target, dt, time) {
  const amount = time <= 0 ? 1 : 1 - Math.exp(-dt / time)
  const next = {}
  let settled = true
  for (const key of Object.keys(target)) {
    const gap = target[key] - current[key]
    if (Math.abs(gap) < 0.1) next[key] = target[key]
    else { next[key] = current[key] + gap * amount; settled = false }
  }
  return { next, settled }
}

const SNAP_MAX_WIDTH = 280
const SNAP_MAX_HEIGHT = 64

/** Where the halo wants to be: around the pointer, or hugging a small control. */
export function haloTarget({ x, y, size, control, pressed }) {
  const press = pressed ? 0.86 : 1
  if (control && control.width <= SNAP_MAX_WIDTH && control.height <= SNAP_MAX_HEIGHT && control.width > 0) {
    // Lean a little toward the pointer so the control feels held, not boxed.
    const lean = (offset, span) => Math.max(-3, Math.min(3, (offset / span) * 6))
    const centerX = control.left + control.width / 2
    const centerY = control.top + control.height / 2
    return {
      x: centerX + lean(x - centerX, control.width),
      y: centerY + lean(y - centerY, control.height),
      width: control.width + 8,
      height: control.height + 8,
      radius: Math.min(control.radius + 4, (control.height + 8) / 2),
    }
  }
  const diameter = (control ? 46 : 34) * size * press
  return { x, y, width: diameter, height: diameter, radius: diameter / 2 }
}
