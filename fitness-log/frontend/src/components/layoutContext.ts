import { createContext, useContext } from 'react'

export interface Breadcrumb { label: string; path?: string }

export interface LayoutContextValue { setBreadcrumbs: (crumbs: Breadcrumb[]) => void }

export const LayoutContext = createContext<LayoutContextValue>({ setBreadcrumbs: () => {} })

export function useLayoutControls(): LayoutContextValue {
  return useContext(LayoutContext)
}
