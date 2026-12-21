// One crisp stroke in the current text color. The earlier version ran an
// endless SVG animation in every icon, which kept the GPU awake at full
// refresh rate even when nothing on screen was changing.
export default function MetalMetricIcon({ icon: Icon, size = 17, className = '' }) {
  return <Icon size={size} strokeWidth={1.8} aria-hidden="true" className={`dashboard-metal-icon ${className}`} />
}
