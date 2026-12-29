import { useState } from 'react'
import SnapButton from '../components/SnapButton'
import { compressImage } from '../utils/imageCompress'
import { apiError } from '../home/homeUtils'
import type { DocumentScan } from './types'
import { postPhoto } from '../services/aiStatus'

interface Props {
  label: string
  /** The values read from the photo, plus the photo itself (to attach as a receipt). */
  onResult: (scan: DocumentScan, imageData: string) => void
  /** Show errors in the parent instead of under the button (for toolbars). */
  onError?: (message: string) => void
}

/** Photograph a registration, inspection certificate or service invoice; the result only prefills a form. */
export default function ScanButton({ label, onResult, onError }: Props) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const pick = async (files: FileList | null) => {
    const file = files?.[0]
    if (!file) return
    setBusy(true); setError(''); onError?.('')
    try {
      const imageData = await compressImage(file)
      const data = await postPhoto<DocumentScan>('/home-log/scan', { imageData })
      onResult(data, imageData)
    } catch (e) { const m = apiError(e, "Couldn't read that document."); if (onError) onError(m); else setError(m) }
    finally { setBusy(false) }
  }

  return (
    <>
      <SnapButton onPick={pick} busy={busy} label={label} icon="bi-upc-scan"
        hint="A registration, inspection certificate (WOF, MOT…), insurance renewal or service invoice. You'll check every value before it's saved." />
      {error && <div className="hx-alert hx-alert-error" role="alert" style={{ width: '100%', marginTop: 8 }}>{error}</div>}
    </>
  )
}
