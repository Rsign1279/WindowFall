import { useId } from 'react'
import { RotateCcw } from 'lucide-react'
import { CURSOR_COLORS, CURSOR_RANGES, CURSOR_STYLES, DEFAULT_CURSOR, cursorPreference } from '../../lib/cursorPreferences'
import { CursorArrow, useCursorSupported } from '../SmoothCursor'
import './cursor-settings.css'

function Switch({ label, hint, checked, disabled, onChange }) {
  const id = useId()
  return <label className="cursor-row" htmlFor={id}>
    <span><strong>{label}</strong>{hint && <small id={`${id}-hint`}>{hint}</small>}</span>
    <input id={id} type="checkbox" role="switch" className="wf-switch" checked={checked} disabled={disabled} aria-describedby={hint ? `${id}-hint` : undefined} onChange={event => onChange(event.target.checked)} />
  </label>
}

function Range({ label, value, text, range, disabled, low, high, onChange }) {
  const id = useId()
  const fill = ((value - range.min) / (range.max - range.min)) * 100
  return <div className="cursor-range">
    <div><label htmlFor={id}>{label}</label><span className="cursor-value" aria-hidden="true">{text}</span></div>
    <input id={id} type="range" className="wf-range" {...range} value={value} disabled={disabled} aria-valuetext={text} style={{ '--fill': `${fill}%` }} onChange={event => onChange(Number(event.target.value))} />
    <div aria-hidden="true"><small>{low}</small><small>{high}</small></div>
  </div>
}

export default function CursorSettings() {
  const cursor = cursorPreference.use()
  const supported = useCursorSupported()
  const set = change => cursorPreference.write({ ...cursor, ...change })
  const off = !cursor.enabled
  const changed = JSON.stringify(cursor) !== JSON.stringify(DEFAULT_CURSOR)

  return <div className="cursor-settings">
    <div className="wallpaper-intro"><h3>Smooth cursor</h3><p>The tip always sits exactly where you click. Only the halo glides.</p></div>
    {!supported && <p className="cursor-notice" role="status">Your normal pointer is in use because this device has no mouse, or Windows is set to reduce animations or use a contrast theme.</p>}
    <Switch label="Use the smooth cursor" hint="Text fields keep the normal text cursor." checked={cursor.enabled} onChange={enabled => set({ enabled })} />

    <fieldset disabled={off}>
      <legend>Style</legend>
      <div className="cursor-styles">{CURSOR_STYLES.map(({ id, name, hint }) => <label key={id} className="cursor-style">
        <input type="radio" name="cursor-style" className="sr-only" value={id} checked={cursor.style === id} onChange={() => set({ style: id })} aria-label={`${name}: ${hint}`} />
        <span className="cursor-sample" data-style={id} aria-hidden="true"><i />{id === 'dot' || id === 'light' ? <b /> : <CursorArrow />}</span>
        <strong>{name}</strong><small>{hint}</small>
      </label>)}</div>
    </fieldset>

    <fieldset disabled={off}>
      <legend>Color</legend>
      <div className="wf-swatches">
        {CURSOR_COLORS.map(({ id, name }) => <label key={id} className="wf-swatch" data-swatch={id} style={{ '--swatch-custom': cursor.customColor }}>
          <input type="radio" name="cursor-color" className="sr-only" value={id} checked={cursor.color === id} onChange={() => set({ color: id })} /><i aria-hidden="true" /><span>{name}</span>
        </label>)}
        {cursor.color === 'custom' && <input type="color" aria-label="Custom cursor color" value={cursor.customColor} onChange={event => set({ customColor: event.target.value })} />}
      </div>
    </fieldset>

    <fieldset disabled={off}>
      <legend className="sr-only">Feel</legend>
      <Range label="Size" value={cursor.size} text={`${Math.round(cursor.size * 100)}%`} range={CURSOR_RANGES.size} low="Small" high="Large" onChange={size => set({ size })} />
      <Range label="Smoothness" value={cursor.smoothness} text={cursor.smoothness === 0 ? 'Off' : `${cursor.smoothness}%`} range={CURSOR_RANGES.smoothness} low="Instant" high="Floaty" onChange={smoothness => set({ smoothness })} />
      <Switch label="Snap to buttons" hint="The halo wraps around small controls." checked={cursor.snap} onChange={snap => set({ snap })} />
      <Switch label="Click ripple" checked={cursor.ripple} onChange={ripple => set({ ripple })} />
      <Switch label="Trail" checked={cursor.trail} onChange={trail => set({ trail })} />
    </fieldset>

    <div className="cursor-playground" role="group" aria-label="Try the cursor"><p>Try it here</p><div><button type="button">Button</button><button type="button" className="is-round" aria-label="Round button"><RotateCcw size={15} aria-hidden="true" /></button><input aria-label="Text field" placeholder="Text field" /></div></div>

    <div className="cursor-footer"><p className="wallpaper-note">Saved in this browser and applied right away.</p><button type="button" className="btn-secondary" disabled={!changed} onClick={() => cursorPreference.write(DEFAULT_CURSOR)}>Reset</button></div>
  </div>
}
