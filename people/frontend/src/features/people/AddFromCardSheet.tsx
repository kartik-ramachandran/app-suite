import { useRef, useState, type ChangeEvent, type FormEvent } from 'react'
import axios from 'axios'
import Sheet from '../../components/Sheet'
import PhosphorIcon from '../../components/PhosphorIcon'
import { errorMessage, errorStatus } from '../../utils/errors'
import { compressImage } from '../../utils/imageCompress'
import { importVCard, saveCard, scanCard, type CardContact, type Person } from './peopleApi'
import { importSummary } from './peopleFormat'

type Tab = 'vcard' | 'photo'

interface Props {
  open: boolean
  scanAvailable: boolean
  onClose: () => void
  /** Called after a save, with a line for the notice and the person to show (if one). */
  onDone: (notice: string, person?: Person) => Promise<void>
}

const FIELDS: { key: keyof CardContact; label: string; type?: string }[] = [
  { key: 'name', label: 'Name' }, { key: 'email', label: 'Email', type: 'email' }, { key: 'phone', label: 'Phone', type: 'tel' },
  { key: 'mobile', label: 'Mobile', type: 'tel' }, { key: 'company', label: 'Company' }, { key: 'title', label: 'Job title' },
  { key: 'website', label: 'Website' }, { key: 'address', label: 'Address' },
]

/**
 * Add contacts from business cards. Card Scanner reads a card and hands it
 * back without keeping it, so People reads cards itself: paste vCards (from
 * Card Scanner's export, a phone or a mail app), or scan a photo of a card and
 * check what was read before saving. Both match by email, then name.
 */
export default function AddFromCardSheet({ open, scanAvailable, onClose, onDone }: Props) {
  if (!open) return null
  return <Inner scanAvailable={scanAvailable} onClose={onClose} onDone={onDone} />
}

function Inner({ scanAvailable, onClose, onDone }: Omit<Props, 'open'>) {
  const [tab, setTab] = useState<Tab>('vcard')
  const [text, setText] = useState('')
  const [card, setCard] = useState<CardContact | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const fileInput = useRef<HTMLInputElement>(null)

  const submitVCard = async (e: FormEvent) => {
    e.preventDefault()
    if (!text.trim()) { setError('Paste one or more vCards first.'); return }
    setBusy(true); setError('')
    try {
      const r = await importVCard(text)
      await onDone(importSummary(r, 'vCards'))
    } catch (err) { setError(errorMessage(err, 'Could not read those contacts.')); setBusy(false) }
  }

  const onPhoto = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0]
    e.target.value = ''
    if (!file) return
    setBusy(true); setError(''); setCard(null)
    try {
      const data = await compressImage(file)
      setCard(await scanCard(data))
    } catch (err) {
      setError(errorStatus(err) === 503
        ? "AI isn't set up, so photos can't be read. Paste a vCard or add the person by hand."
        : !axios.isAxiosError(err) && err instanceof Error ? err.message : errorMessage(err, 'Could not read that card.'))
    } finally { setBusy(false) }
  }

  const submitCard = async (e: FormEvent) => {
    e.preventDefault()
    if (!card) return
    if (!card.name?.trim() && !card.email?.trim()) { setError('The card needs at least a name or an email.'); return }
    setBusy(true); setError('')
    try {
      const r = await saveCard(card)
      await onDone(r.status === 'created' ? `Added ${r.person.name}.` : `Added the card to ${r.person.name}, who was already here.`, r.person)
    } catch (err) { setError(errorMessage(err, 'Could not save the card.')); setBusy(false) }
  }

  const formId = 'pp-card-form'
  return (
    <Sheet
      open
      title="Add from a business card"
      onClose={onClose}
      footer={<>
        <button type="button" className="mod-btn" onClick={onClose}>Cancel</button>
        {(tab === 'vcard' || card) && (
          <button type="submit" form={formId} className="mod-btn mod-btn-primary" disabled={busy}>
            {busy ? 'Saving…' : tab === 'vcard' ? 'Add contacts' : 'Save person'}
          </button>
        )}
      </>}
    >
      <div className="pp-chips" role="tablist" aria-label="How to add">
        <button type="button" role="tab" aria-selected={tab === 'vcard'} className={`pp-chip${tab === 'vcard' ? ' active' : ''}`} onClick={() => { setTab('vcard'); setError('') }}>
          Paste a vCard
        </button>
        <button type="button" role="tab" aria-selected={tab === 'photo'} className={`pp-chip${tab === 'photo' ? ' active' : ''}`} onClick={() => { setTab('photo'); setError('') }}>
          Scan a photo
        </button>
      </div>
      {error && <div className="mod-alert mod-alert-error" role="alert"><PhosphorIcon className="bi bi-exclamation-triangle" aria-hidden="true" /> {error}</div>}

      {tab === 'vcard' ? (
        <form id={formId} onSubmit={submitVCard} className="pp-form">
          <label className="mod-field"><span>vCard text</span>
            <textarea value={text} onChange={e => setText(e.target.value)} rows={10} spellCheck={false}
              placeholder={'BEGIN:VCARD\nVERSION:3.0\nFN:Ana Lopez\nEMAIL:ana@example.com\nEND:VCARD'} />
            <small>Paste one or many. Someone already here (same email, or the same name) is updated instead of added twice.</small>
          </label>
        </form>
      ) : (
        <div className="pp-form">
          {!scanAvailable && (
            <div className="mod-alert mod-alert-info"><PhosphorIcon className="bi bi-info-circle" aria-hidden="true" /> AI isn't set up, so photos can't be read. Paste a vCard or add the person by hand.</div>
          )}
          <input ref={fileInput} type="file" accept="image/jpeg,image/png,image/webp" capture="environment" className="mod-visually-hidden" onChange={e => void onPhoto(e)} tabIndex={-1} aria-hidden="true" />
          <button type="button" className="mod-btn" onClick={() => fileInput.current?.click()} disabled={busy || !scanAvailable}>
            {busy && !card ? <span className="mod-spin" aria-hidden="true" /> : <PhosphorIcon className="bi bi-camera" aria-hidden="true" />}
            {busy && !card ? 'Reading the card…' : card ? 'Scan another photo' : 'Choose or take a photo'}
          </button>
          <p className="pp-muted">The photo is read and then discarded; only what you save below is kept.</p>
          {card && (
            <form id={formId} onSubmit={submitCard} className="pp-form" aria-label="Check what was read">
              {FIELDS.map(f => (
                <label key={f.key} className="mod-field"><span>{f.label}</span>
                  <input type={f.type ?? 'text'} value={card[f.key] ?? ''} maxLength={300}
                    onChange={e => setCard(c => c ? { ...c, [f.key]: e.target.value } : c)} />
                </label>
              ))}
            </form>
          )}
        </div>
      )}
    </Sheet>
  )
}
