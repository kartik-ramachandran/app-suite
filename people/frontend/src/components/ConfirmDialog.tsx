import { useState } from 'react'
import Sheet from './Sheet'

interface Props {
  open: boolean
  title: string
  message: string
  confirmLabel: string
  onCancel: () => void
  onConfirm: () => Promise<void>
}

/** A yes/no question before something that can't be undone. */
export default function ConfirmDialog({ open, title, message, confirmLabel, onCancel, onConfirm }: Props) {
  const [busy, setBusy] = useState(false)
  const confirm = async () => {
    setBusy(true)
    try { await onConfirm() } finally { setBusy(false) }
  }
  return (
    <Sheet
      open={open}
      title={title}
      onClose={onCancel}
      footer={<>
        <button type="button" className="mod-btn" onClick={onCancel}>Cancel</button>
        <button type="button" className="mod-btn mod-btn-danger" onClick={() => void confirm()} disabled={busy}>{busy ? 'Working…' : confirmLabel}</button>
      </>}
    >
      <p className="pp-muted">{message}</p>
    </Sheet>
  )
}
