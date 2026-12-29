import { useCallback, useState } from 'react'

/** A one-line toast that hides itself. `toast` is '' while nothing is shown. */
export function useToast(durationMs = 2000) {
  const [toast, setToast] = useState('')
  const showToast = useCallback((message: string) => {
    setToast(message)
    setTimeout(() => setToast(''), durationMs)
  }, [durationMs])
  return { toast, showToast }
}
