import { useState, type FormEvent } from 'react'
import { errorMessage } from '../../utils/errors'
import Sheet from '../../components/Sheet'
import { splitList } from './peopleFormat'
import type { Person, PersonInput } from './peopleApi'

interface Props {
  open: boolean
  person: Person | null
  onClose: () => void
  onSave: (input: PersonInput) => Promise<void>
}

/** Add or edit a person, in a side sheet. */
export default function PersonForm({ open, person, onClose, onSave }: Props) {
  // Remount per person so the fields start from that person's values.
  return open ? <PersonFormInner key={person?.id ?? 'new'} person={person} onClose={onClose} onSave={onSave} /> : null
}

function PersonFormInner({ person, onClose, onSave }: Omit<Props, 'open'>) {
  const [name, setName] = useState(person?.name ?? '')
  const [emails, setEmails] = useState(person?.emails.join(', ') ?? '')
  const [phones, setPhones] = useState(person?.phones.join(', ') ?? '')
  const [company, setCompany] = useState(person?.company ?? '')
  const [role, setRole] = useState(person?.role ?? '')
  const [tags, setTags] = useState(person?.tags.join(', ') ?? '')
  const [birthday, setBirthday] = useState(person?.birthday ?? '')
  const [every, setEvery] = useState(person?.contactEveryDays ? String(person.contactEveryDays) : '')
  const [lastContacted, setLastContacted] = useState(person?.lastContactedAt ?? '')
  const [notes, setNotes] = useState(person?.notes ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!name.trim()) { setError('Give the person a name.'); return }
    setBusy(true); setError('')
    try {
      await onSave({
        name: name.trim(),
        emails: splitList(emails),
        phones: splitList(phones),
        company: company.trim() || null,
        role: role.trim() || null,
        tags: splitList(tags).map(t => t.toLowerCase()),
        birthday: birthday.trim() || null,
        contactEveryDays: every.trim() ? Number(every) : null,
        lastContactedAt: lastContacted || null,
        notes: notes.trim() || null,
      })
    } catch (err) {
      setError(errorMessage(err, 'Could not save.'))
      setBusy(false)
    }
  }

  const formId = 'pp-person-form'
  return (
    <Sheet
      open
      title={person ? `Edit ${person.name}` : 'Add a person'}
      onClose={onClose}
      footer={<>
        <button type="button" className="mod-btn" onClick={onClose}>Cancel</button>
        <button type="submit" form={formId} className="mod-btn mod-btn-primary" disabled={busy}>
          {busy ? 'Saving…' : 'Save'}
        </button>
      </>}
    >
      <form id={formId} onSubmit={submit} className="pp-form" noValidate>
        {error && <div className="mod-alert mod-alert-error" role="alert">{error}</div>}
        <label className="mod-field"><span>Name</span>
          <input value={name} onChange={e => setName(e.target.value)} required maxLength={200} autoComplete="off" />
        </label>
        <label className="mod-field"><span>Emails</span>
          <input value={emails} onChange={e => setEmails(e.target.value)} placeholder="ana@example.com, ana@work.example" inputMode="email" />
          <small>Separate several with commas. Used to match meetings and imports.</small>
        </label>
        <label className="mod-field"><span>Phones</span>
          <input value={phones} onChange={e => setPhones(e.target.value)} inputMode="tel" />
        </label>
        <div className="pp-form-row">
          <label className="mod-field"><span>Company</span>
            <input value={company} onChange={e => setCompany(e.target.value)} maxLength={200} />
          </label>
          <label className="mod-field"><span>Role</span>
            <input value={role} onChange={e => setRole(e.target.value)} maxLength={200} />
          </label>
        </div>
        <label className="mod-field"><span>Tags</span>
          <input value={tags} onChange={e => setTags(e.target.value)} placeholder="family, work" />
        </label>
        <div className="pp-form-row">
          <label className="mod-field"><span>Birthday</span>
            <input value={birthday} onChange={e => setBirthday(e.target.value)} placeholder="1990-02-14 or 02-14" />
            <small>Leave the year off if you don't know it.</small>
          </label>
          <label className="mod-field"><span>Catch up every (days)</span>
            <input type="number" min={1} max={3650} value={every} onChange={e => setEvery(e.target.value)} placeholder="e.g. 30" />
          </label>
        </div>
        <label className="mod-field"><span>Last in touch</span>
          <input type="date" value={lastContacted} onChange={e => setLastContacted(e.target.value)} />
        </label>
        <label className="mod-field"><span>Notes</span>
          <textarea value={notes} onChange={e => setNotes(e.target.value)} maxLength={4000} />
        </label>
      </form>
    </Sheet>
  )
}
