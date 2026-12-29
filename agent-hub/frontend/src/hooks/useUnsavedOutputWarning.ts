import { useEffect } from 'react'

const LEAVE_WARNING = 'Generated content on this page is not saved. Copy it somewhere else before leaving, or it will be lost.'

/** Ask the browser to confirm leaving the page while unsaved generated output is shown. */
export function useUnsavedOutputWarning(shouldWarn: boolean) {
  useEffect(() => {
    if (!shouldWarn) return

    const handleBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault()
      event.returnValue = LEAVE_WARNING
      return LEAVE_WARNING
    }

    window.addEventListener('beforeunload', handleBeforeUnload)
    return () => window.removeEventListener('beforeunload', handleBeforeUnload)
  }, [shouldWarn])
}
