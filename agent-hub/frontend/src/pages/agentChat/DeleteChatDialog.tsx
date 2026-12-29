import { useEffect, useState } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'

/** Confirms deleting a chat; it cannot be dismissed while the deletion runs. */
export default function DeleteChatDialog({ title, onDelete, onCancel }: {
  title: string
  onDelete: () => Promise<void>
  onCancel: () => void
}) {
  const [deleting, setDeleting] = useState(false)

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !deleting) onCancel()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [deleting, onCancel])

  const handleDelete = async () => {
    if (deleting) return
    setDeleting(true)
    try {
      await onDelete()
    } finally {
      setDeleting(false)
    }
  }

  return (
    <div className="ac-dialog-overlay" onClick={() => { if (!deleting) onCancel() }}>
      <div
        className="ac-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="ac-delete-title"
        onClick={e => e.stopPropagation()}
      >
        <div className="ac-dialog-icon"><PhosphorIcon className="bi bi-trash3" /></div>
        <div className="ac-dialog-copy">
          <h2 id="ac-delete-title">Delete chat?</h2>
          <p>
            This will permanently remove <strong>{title}</strong> and all messages in it.
          </p>
        </div>
        <div className="ac-dialog-actions">
          <button className="ac-dialog-cancel" onClick={onCancel} disabled={deleting}>
            Cancel
          </button>
          <button className="ac-dialog-delete" onClick={handleDelete} disabled={deleting}>
            {deleting ? <PhosphorIcon className="bi bi-arrow-repeat ac-spin" /> : <PhosphorIcon className="bi bi-trash3" />}
            Delete
          </button>
        </div>
      </div>
    </div>
  )
}
