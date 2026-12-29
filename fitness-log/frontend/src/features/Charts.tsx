/**
 * Small SVG charts: no chart library. Colours come from CSS classes that use
 * the theme tokens, so they follow Paper and dark mode.
 */
const W = 640
const H = 220
const PAD = { l: 48, r: 12, t: 12, b: 28 }

function ticks(min: number, max: number, count = 4): number[] {
  if (min === max) return [min]
  const step = (max - min) / count
  return Array.from({ length: count + 1 }, (_, i) => min + step * i)
}

const shortDate = (d: string) => d.length >= 10 ? `${d.slice(8, 10)}/${d.slice(5, 7)}` : d

export interface LineSeries { label: string; values: (number | null)[]; className: string; dashed?: boolean }

export function LineChart({ labels, series, highlight = [], format = v => String(Math.round(v)), title }: {
  labels: string[]
  series: LineSeries[]
  highlight?: number[]
  format?: (v: number) => string
  title: string
}) {
  const all = series.flatMap(s => s.values).filter((v): v is number => v != null && isFinite(v))
  if (labels.length === 0 || all.length === 0) return <p className="fl-muted">Nothing to chart yet.</p>
  const lo = Math.min(...all)
  const hi = Math.max(...all)
  const pad = (hi - lo) * 0.1 || Math.max(1, hi * 0.05)
  const min = lo - pad
  const max = hi + pad
  const x = (i: number) => labels.length === 1 ? (PAD.l + W - PAD.r) / 2 : PAD.l + (i * (W - PAD.l - PAD.r)) / (labels.length - 1)
  const y = (v: number) => PAD.t + (1 - (v - min) / (max - min)) * (H - PAD.t - PAD.b)
  const every = Math.max(1, Math.ceil(labels.length / 6))
  const last = series[0].values.filter(v => v != null).slice(-1)[0]
  return (
    <figure className="fl-chart">
      <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={`${title}. ${labels.length} points${last != null ? `, latest ${format(last)}` : ''}.`}>
        {ticks(min, max).map((t, i) => (
          <g key={i}>
            <line className="fl-grid" x1={PAD.l} x2={W - PAD.r} y1={y(t)} y2={y(t)} />
            <text className="fl-axis" x={PAD.l - 6} y={y(t) + 4} textAnchor="end">{format(t)}</text>
          </g>
        ))}
        {labels.map((l, i) => i % every === 0 && <text key={l + i} className="fl-axis" x={x(i)} y={H - 8} textAnchor="middle">{shortDate(l)}</text>)}
        {series.map(s => {
          const pts = s.values.map((v, i) => v == null ? null : `${x(i)},${y(v)}`).filter(Boolean).join(' ')
          return <polyline key={s.label} className={`fl-line ${s.className}`} points={pts} strokeDasharray={s.dashed ? '6 4' : undefined} />
        })}
        {series[0].values.map((v, i) => v == null ? null : (
          <circle key={i} className={highlight.includes(i) ? 'fl-dot pr' : `fl-dot ${series[0].className}`} cx={x(i)} cy={y(v)} r={highlight.includes(i) ? 6 : 3.5}>
            <title>{`${labels[i]}: ${format(v)}${highlight.includes(i) ? ' (record)' : ''}`}</title>
          </circle>
        ))}
      </svg>
      {series.length > 1 && (
        <figcaption className="fl-legend">
          {series.map(s => <span key={s.label}><i className={`fl-swatch ${s.className}`} aria-hidden="true" /> {s.label}</span>)}
        </figcaption>
      )}
    </figure>
  )
}

export function BarChart({ labels, values, format = v => String(Math.round(v)), title, className = 'a' }: {
  labels: string[]
  values: number[]
  format?: (v: number) => string
  title: string
  className?: string
}) {
  if (labels.length === 0) return <p className="fl-muted">Nothing to chart yet.</p>
  const max = Math.max(...values, 1)
  const band = (W - PAD.l - PAD.r) / labels.length
  const y = (v: number) => PAD.t + (1 - v / max) * (H - PAD.t - PAD.b)
  const every = Math.max(1, Math.ceil(labels.length / 8))
  return (
    <figure className="fl-chart">
      <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={`${title}. ${labels.length} bars, highest ${format(Math.max(...values, 0))}.`}>
        {ticks(0, max).map((t, i) => (
          <g key={i}>
            <line className="fl-grid" x1={PAD.l} x2={W - PAD.r} y1={y(t)} y2={y(t)} />
            <text className="fl-axis" x={PAD.l - 6} y={y(t) + 4} textAnchor="end">{format(t)}</text>
          </g>
        ))}
        {values.map((v, i) => (
          <rect key={i} className={`fl-bar ${className}`} x={PAD.l + i * band + band * 0.15} width={band * 0.7} y={y(v)} height={Math.max(0, H - PAD.b - y(v))} rx={3}>
            <title>{`${labels[i]}: ${format(v)}`}</title>
          </rect>
        ))}
        {labels.map((l, i) => i % every === 0 && <text key={l + i} className="fl-axis" x={PAD.l + i * band + band / 2} y={H - 8} textAnchor="middle">{shortDate(l)}</text>)}
      </svg>
    </figure>
  )
}
