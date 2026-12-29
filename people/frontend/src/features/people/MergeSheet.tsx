import { useMemo, useState } from 'react'
import { errorMessage } from '../../utils/errors'
import Sheet from '../../components/Sheet'
import { matches } from './peopleFormat'
import type { Person } from './peopleApi'

interface Props {
  open: boolean
  keep: Person | null
  people: Person[]
  onClose: () => void
  onMerge: (ids: number[]) => Promise<void>
}

/** Choose duplicates to fold into the person on screen. */
export default function MergeSheet({ open, keep, people, onClose, onMerge }: Props) {
  if (!open || !keep) return null
  return <MergeInner key={keep.id} keep={keep} people={people} onClose={onClose} onMerge={onMerge} />
}

function MergeInner({ keep, people, onClose, onMerge }: { keep: Person; people: Person[]; onClose: () => void; onMerge: (ids: number[]) => Promise<void> }) {
  const [term, setTerm] = useState('')
  const [chosen, setChosen] = useState<number[]>([])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  // Likely duplicates first: same first name or a shared email.
  const candidates = useMemo(() => {
    const first = keep.name.split(/\s+/)[0]?.toLowerCase() ?? ''
    const score = (p: Person) =>
      (p.emails.some(e => keep.emails.includes(e)) ? 2 : 0) + (p.name.toLowerCase().startsWith(first) ? 1 : 0)
    return people.filter(p => p.id !== keep.id && matches(p, term)).sort((a, b) => score(b) - score(a) || a.name.localeCompare(b.name))
  }, [people, keep, term])

  const toggle = (id: number) => setChosen(c => c.includes(id) ? c.filter(x => x !== id) : [...c, id])
  const submit = async () => {
    setBusy(true); setError('')
    try { await onMerge(chosen) } catch (e) { setError(errorMessage(e, 'Could not merge.')); setBusy(false) }
  }

  return (
    <Sheet
      open
      title={`Merge into ${keep.name}`}
      onClose={onClose}
      footer={<>
        <button type="button" className="mod-btn" onClick={onClose}>Cancel</button>
        <button type="button" className="mod-btn mod-btn-primary" disabled={busy || chosen.length === 0} onClick={submit}>
          {busy ? 'Merging…' : chosen.length ? `Merge ${chosen.length}` : 'Merge'}
        </button>
      </>}
    >
      <p className="pp-muted">
        The people you pick are folded into {keep.name}: their emails, phones, tags and conversations move across, and they are removed.
      </p>
      {error && <div className="mod-alert mod-alert-error" role="alert">{error}</div>}
      <label className="mod-field"><span>Find</span>
        <input type="search" value={term} onChange={e => setTerm(e.target.value)} placeholder="Name or email" />
      </label>
      {candidates.length === 0
        ? <p className="pp-muted">No one else matches.</p>
        : (
          <fieldset className="pp-merge-list">
            <legend className="mod-visually-hidden">People to merge</legend>
            {candidates.slice(0, 100).map(p => (
              <label key={p.id} className="mod-check pp-merge-row">
                <input type="checkbox" checked={chosen.includes(p.id)} onChange={() => toggle(p.id)} />
                <span>
                  <strong>{p.name}</strong>
                  {(p.emails[0] || p.company) && <small> · {p.emails[0] ?? p.company}</small>}
                </span>
              </label>
            ))}
          </fieldset>
        )}
    </Sheet>
  )
}
