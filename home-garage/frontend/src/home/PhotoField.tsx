import { useState } from 'react'
import AuthImage from '../components/AuthImage'
import PhosphorIcon from '../components/PhosphorIcon'
import SnapButton from '../components/SnapButton'
import { compressImage } from '../utils/imageCompress'

interface Props {
  label: string
  /** A new photo as a data URI, or null for none picked. */
  value: string | null
  /** The saved photo's API path, shown until a new one is picked. */
  existingUrl?: string | null
  onChange: (dataUri: string | null) => void
  /** Called when the user removes the saved photo. */
  onRemoveExisting?: () => void
}

/** Pick or take a photo, downscaled before upload, with a preview. */
export default function PhotoField({ label, value, existingUrl, onChange, onRemoveExisting }: Props) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const has = !!value || !!existingUrl

  const pick = async (files: FileList | null) => {
    const file = files?.[0]
    if (!file) return
    setBusy(true); setError('')
    try { onChange(await compressImage(file)) }
    catch { setError("That photo couldn't be read. Try another.") }
    finally { setBusy(false) }
  }

  return (
    <div className="hx-field wide">
      <span className="hx-label">{label}</span>
      {value ? <img className="hx-preview" src={value} alt={`${label} preview`} />
        : existingUrl ? <AuthImage className="hx-preview" src={existingUrl} alt={`${label} preview`} /> : null}
      <div className="hx-inline">
        <SnapButton onPick={pick} busy={busy} busyLabel="Preparing…" label={has ? 'Replace photo' : 'Add photo'} />
        {value && <button type="button" className="hx-btn" onClick={() => onChange(null)}><PhosphorIcon className="bi bi-x-lg" /> Discard new photo</button>}
        {!value && existingUrl && onRemoveExisting && (
          <button type="button" className="hx-btn hx-btn-danger" onClick={onRemoveExisting}><PhosphorIcon className="bi bi-trash" /> Remove photo</button>
        )}
      </div>
      {error && <span className="hx-hint" role="alert">{error}</span>}
    </div>
  )
}
