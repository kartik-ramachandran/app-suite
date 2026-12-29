import { useState } from 'react'
import type { ReactNode } from 'react'
import { Desktop, Moon, SignOut, Sun, Vault } from '@phosphor-icons/react'
import { isLocalMode } from '../services/localMode'
import { nextTheme, saveTheme, storedTheme, type ThemeChoice } from '../services/theme'

const THEME_LABEL: Record<ThemeChoice, string> = { system: 'Theme: follow the system', light: 'Theme: light', dark: 'Theme: dark' }

export default function Layout({ children, onSignOut }: { children: ReactNode; onSignOut: () => void }) {
  const [theme, setTheme] = useState<ThemeChoice>(storedTheme)
  const cycle = () => { const t = nextTheme(theme); saveTheme(t); setTheme(t) }
  const signOut = () => {
    localStorage.removeItem('authToken')
    localStorage.removeItem('user')
    onSignOut()
  }
  const ThemeIcon = theme === 'dark' ? Moon : theme === 'light' ? Sun : Desktop
  return (
    <div className="tm-shell">
      <a className="ui-skip" href="#main">Skip to content</a>
      <header className="tm-header">
        <span className="tm-brand"><Vault weight="duotone" aria-hidden="true" /> <span>Backup &amp; Restore</span></span>
        <div className="tm-user">
          <button type="button" className="ui-icon-btn" onClick={cycle} aria-label={`${THEME_LABEL[theme]}. Change theme`} title={THEME_LABEL[theme]}>
            <ThemeIcon aria-hidden="true" />
          </button>
          {!isLocalMode() && (
            <button type="button" className="tm-signout" onClick={signOut}><SignOut aria-hidden="true" /> Sign out</button>
          )}
        </div>
      </header>
      <main id="main" className="tm-main">{children}</main>
    </div>
  )
}
