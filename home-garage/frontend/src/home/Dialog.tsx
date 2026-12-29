import { useEffect, useId, useRef, type ReactNode } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'

interface Props {
  title: string
  onClose: () => void
  children: ReactNode
}

/** A modal dialog: labelled, closes on Escape or the backdrop, focus moves in and back. */
export default function Dialog({ title, onClose, children }: Props) {
  const titleId = useId()
  const ref = useRef<HTMLDivElement>(null)
  const closeRef = useRef(onClose)
  useEffect(() => { closeRef.current = onClose }, [onClose])

  useEffect(() => {
    const before = document.activeElement as HTMLElement | null
    const first = ref.current?.querySelector<HTMLElement>('input, select, textarea, button:not(.hx-dialog-close)')
    ;(first ?? ref.current)?.focus()
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') closeRef.current() }
    document.addEventListener('keydown', onKey)
    return () => { document.removeEventListener('keydown', onKey); before?.focus?.() }
  }, [])

  return (
    <div className="hx-backdrop" onMouseDown={e => { if (e.target === e.currentTarget) onClose() }}>
      <div className="hx-dialog" role="dialog" aria-modal="true" aria-labelledby={titleId} ref={ref} tabIndex={-1}>
        <button type="button" className="hx-icon-btn hx-dialog-close" aria-label="Close" onClick={onClose}>
          <PhosphorIcon className="bi bi-x-lg" />
        </button>
        <h2 id={titleId}>{title}</h2>
        {children}
      </div>
    </div>
  )
}
