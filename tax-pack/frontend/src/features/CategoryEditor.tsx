import { useState } from 'react'
import { PlusIcon, SlidersHorizontalIcon, TrashIcon } from '@phosphor-icons/react'
import { SOURCE_LABELS, type MappingRow, type TaxSettings } from './types'

interface Row { original: string | null; name: string; deductible: boolean }
interface Props { settings: TaxSettings; onSave: (body: object, message: string) => Promise<void> }

/** Edit the category set (rename, add, remove, deductible) and how each source's own categories map onto it. */
export default function CategoryEditor({ settings, onSave }: Props) {
  const [open, setOpen] = useState(false)
  const [rows, setRows] = useState<Row[]>([])
  const [mapping, setMapping] = useState<MappingRow[]>([])
  const [saving, setSaving] = useState(false)
  const [problem, setProblem] = useState('')

  const start = () => {
    setRows(settings.categories.map(c => ({ original: c.name, name: c.name, deductible: c.deductible })))
    setMapping(settings.mapping)
    setProblem('')
    setOpen(true)
  }

  const save = async () => {
    const names = rows.map(r => r.name.trim())
    if (names.some(n => !n)) { setProblem('Every category needs a name.'); return }
    if (new Set(names.map(n => n.toLowerCase())).size !== names.length) { setProblem('Two categories have the same name.'); return }
    const renames: Record<string, string> = {}
    rows.forEach(r => { if (r.original && r.original !== r.name.trim()) renames[r.original] = r.name.trim() })
    const valid = new Set(names)
    const mapped = mapping.map(m => {
      const renamed = renames[m.category] ?? m.category
      return { ...m, category: valid.has(renamed) ? renamed : 'Other' }
    })
    setSaving(true); setProblem('')
    await onSave({ categories: rows.map(r => ({ name: r.name.trim(), deductible: r.deductible })), renames, mapping: mapped }, 'Categories saved.')
    setSaving(false)
    setOpen(false)
  }

  const names = rows.map(r => r.name.trim()).filter(Boolean)
  // Follow a rename being typed, and fall back to Other for a removed category.
  const shown = (category: string) => {
    const row = rows.find(r => r.original === category)
    const name = row ? row.name.trim() : category
    return names.includes(name) ? name : 'Other'
  }

  return (
    <section className="ldg-section no-print" aria-labelledby="cat-h">
      <div className="ldg-spread">
        <h2 id="cat-h">Categories</h2>
        {!open && <button className="ldg-btn" type="button" onClick={start}><SlidersHorizontalIcon aria-hidden="true" /> Edit categories</button>}
      </div>
      {!open && <p className="ldg-muted">{settings.categories.length} categories; {settings.categories.filter(c => c.deductible).length} marked deductible or business.</p>}
      {open && (
        <>
          {problem && <div className="ldg-error" role="alert">{problem}</div>}
          <ul className="ldg-list">
            {rows.map((r, i) => (
              <li key={i} className="ldg-row">
                <label className="ldg-field" style={{ flex: '2 1 220px' }}><span>Name</span>
                  <input className="ldg-input" value={r.name} maxLength={60} disabled={r.original === 'Other'}
                    onChange={e => setRows(list => list.map((x, j) => j === i ? { ...x, name: e.target.value } : x))} /></label>
                <label className="ldg-checklabel">
                  <input className="ldg-check" type="checkbox" checked={r.deductible} onChange={e => setRows(list => list.map((x, j) => j === i ? { ...x, deductible: e.target.checked } : x))} />
                  <span>Deductible or business</span>
                </label>
                {r.original !== 'Other' && (
                  <button className="ldg-btn small danger" type="button" aria-label={`Remove ${r.name || 'category'}`} onClick={() => setRows(list => list.filter((_, j) => j !== i))}>
                    <TrashIcon aria-hidden="true" />
                  </button>
                )}
              </li>
            ))}
          </ul>
          <div className="ldg-row" style={{ marginTop: 10 }}>
            <button className="ldg-btn" type="button" disabled={rows.length >= 40} onClick={() => setRows(list => [...list, { original: null, name: '', deductible: false }])}>
              <PlusIcon aria-hidden="true" /> Add a category
            </button>
          </div>

          <h3>How each source's categories are filed</h3>
          <div className="ldg-table-wrap">
            <table className="ldg-table">
              <thead><tr><th scope="col">From</th><th scope="col">Their category</th><th scope="col">Files under</th></tr></thead>
              <tbody>{mapping.map((m, i) => (
                <tr key={`${m.source}:${m.sourceCategory}`}>
                  <td>{SOURCE_LABELS[m.source] ?? m.source}</td>
                  <td>{m.sourceCategory}</td>
                  <td>
                    <label className="sr-only" htmlFor={`map-${i}`}>{SOURCE_LABELS[m.source]} {m.sourceCategory} files under</label>
                    <select id={`map-${i}`} className="ldg-select" value={shown(m.category)}
                      onChange={e => setMapping(list => list.map((x, j) => j === i ? { ...x, category: e.target.value } : x))}>
                      {names.map(n => <option key={n} value={n}>{n}</option>)}
                    </select>
                  </td>
                </tr>
              ))}</tbody>
            </table>
          </div>
          <div className="ldg-row" style={{ marginTop: 12 }}>
            <button className="ldg-btn primary" type="button" onClick={save} disabled={saving}>{saving ? 'Saving…' : 'Save categories'}</button>
            <button className="ldg-btn" type="button" onClick={() => setOpen(false)}>Cancel</button>
          </div>
        </>
      )}
    </section>
  )
}
