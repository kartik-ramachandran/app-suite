import { createContext, useContext, type ReactNode } from 'react'

// Kept out of AuthenticatedLayout.tsx so that file exports only a component
// (React Fast Refresh can then hot-swap it without a full reload).

export interface Breadcrumb {
  label: string
  path?: string
}

interface LayoutContextValue {
  setBreadcrumbs: (b: Breadcrumb[]) => void
  setHeaderActions: (a: ReactNode) => void
}

export const LayoutContext = createContext<LayoutContextValue>({
  setBreadcrumbs: () => {},
  setHeaderActions: () => {},
})

/** Pages call this to set the shared header's breadcrumbs and actions. */
export function useLayoutControls() {
  return useContext(LayoutContext)
}
