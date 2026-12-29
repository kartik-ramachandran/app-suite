import { compactNumber, usd, type UsageSlice } from './types'

/** A ranked list of slices as horizontal bars, with the numbers in text. */
export default function Bars({ title, slices, name }: { title: string; slices: UsageSlice[]; name: (s: UsageSlice) => string }) {
  const max = Math.max(...slices.map(s => s.totalTokens), 1)
  return (
    <section className="ldg-section" aria-label={title}>
      <h2>{title}</h2>
      {slices.length === 0 ? <p className="ldg-muted">No calls in this range.</p> : (
        <ul className="ldg-bars" style={{ listStyle: 'none', margin: 0, padding: 0 }}>
          {slices.slice(0, 15).map(s => (
            <li key={s.key} className="ldg-bar">
              <span className="name" title={name(s)}>{name(s)}</span>
              <span className="track" aria-hidden="true"><span className="fill" style={{ width: `${(s.totalTokens / max) * 100}%` }} /></span>
              <span className="amt">{compactNumber(s.totalTokens)} tokens · {usd(s.costUsd)}</span>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
