import { useEffect, useId, useRef, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import PhosphorIcon from './PhosphorIcon'

interface SheetProps {
  open: boolean
  title: string
  onClose: () => void
  children: ReactNode
  /** Buttons pinned to the bottom of the panel. */
  footer?: ReactNode
}

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'

/**
 * A side panel (a bottom sheet on phones) for forms. Modal: focus moves in on
 * open, Tab stays inside, Escape closes, and focus returns to whatever opened it.
 */
export default function Sheet({ open, title, onClose, children, footer }: SheetProps) {
  const panel = useRef<HTMLDivElement>(null)
  const titleId = useId()
  const close = useRef(onClose)
  useEffect(() => { close.current = onClose }, [onClose])

  useEffect(() => {
    if (!open) return
    const opener = document.activeElement as HTMLElement | null
    const first = panel.current?.querySelector<HTMLElement>(FOCUSABLE)
    ;(first ?? panel.current)?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.preventDefault(); close.current(); return }
      if (e.key !== 'Tab' || !panel.current) return
      const items = Array.from(panel.current.querySelectorAll<HTMLElement>(FOCUSABLE))
      if (items.length === 0) return
      const [head, tail] = [items[0], items[items.length - 1]]
      if (e.shiftKey && document.activeElement === head) { e.preventDefault(); tail.focus() }
      else if (!e.shiftKey && document.activeElement === tail) { e.preventDefault(); head.focus() }
    }
    window.addEventListener('keydown', onKey)
    return () => { window.removeEventListener('keydown', onKey); opener?.focus?.() }
  }, [open])

  if (!open) return null
  return createPortal(
    <div className="mod-sheet-overlay" onClick={onClose}>
      <div ref={panel} className="mod-sheet" role="dialog" aria-modal="true" aria-labelledby={titleId} tabIndex={-1} onClick={e => e.stopPropagation()}>
        <div className="mod-sheet-head">
          <h2 id={titleId}>{title}</h2>
          <button type="button" className="mod-icon-btn" onClick={onClose} aria-label="Close">
            <PhosphorIcon className="bi bi-x-lg" aria-hidden="true" />
          </button>
        </div>
        <div className="mod-sheet-body">{children}</div>
        {footer && <div className="mod-sheet-foot">{footer}</div>}
      </div>
    </div>,
    document.body,
  )
}
