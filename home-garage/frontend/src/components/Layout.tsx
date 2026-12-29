import { useState, type ReactNode } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import PhosphorIcon from './PhosphorIcon'
import { isLocalMode } from '../services/localMode'
import { APP } from '../app'
import { isDark, setDark } from '../services/theme'

interface StoredUser { name?: string }

function storedUser(): StoredUser | null {
  try { return JSON.parse(localStorage.getItem('user') || 'null') as StoredUser | null } catch { return null }
}

export default function Layout({ children }: { children: ReactNode }) {
  const navigate = useNavigate()
  const [dark, setDarkState] = useState(isDark)
  const user = storedUser()

  const signOut = () => {
    localStorage.removeItem('authToken')
    localStorage.removeItem('user')
    navigate('/signin')
  }
  const toggleDark = () => { setDark(!dark); setDarkState(!dark) }

  return (
    <div className="tm-shell">
      <a href="#main" className="hx-skip">Skip to content</a>
      <header className="tm-header">
        <Link to="/" className="tm-brand">
          <PhosphorIcon className={`bi bi-${APP.icon}`} />
          <span>{APP.title}</span>
        </Link>
        <div className="tm-user">
          <button type="button" className="tm-signout" onClick={toggleDark} aria-pressed={dark} aria-label={dark ? 'Use light mode' : 'Use dark mode'} title={dark ? 'Light mode' : 'Dark mode'}>
            <PhosphorIcon className={`bi bi-${dark ? 'sun' : 'moon'}`} />
          </button>
          {user?.name && !isLocalMode() && <span className="tm-user-name">{user.name}</span>}
          {!isLocalMode() && (
            <button type="button" className="tm-signout" onClick={signOut}>
              <PhosphorIcon className="bi bi-sign-out" /> Sign out
            </button>
          )}
        </div>
      </header>
      <main id="main" className="tm-main">{children}</main>
    </div>
  )
}
