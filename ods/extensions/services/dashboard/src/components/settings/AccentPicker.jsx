import { ACCENTS, accentPreference, applyAccent } from '../../lib/accent'

export default function AccentPicker() {
  const accent = accentPreference.use()
  return <fieldset className="accent-picker">
    <legend>Accent color</legend>
    <div className="wf-swatches">{ACCENTS.map(({ id, name }) => <label key={id} className="wf-swatch" data-accent={id}>
      <input type="radio" name="accent-color" className="sr-only" value={id} checked={accent === id} onChange={() => { accentPreference.write(id); applyAccent(id) }} /><i aria-hidden="true" /><span>{name}</span>
    </label>)}</div>
  </fieldset>
}
