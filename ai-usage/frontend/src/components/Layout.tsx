import { useState, type ReactNode } from 'react'
import { Link, NavLink, useNavigate } from 'react-router-dom'
import { MoonIcon, SignOutIcon, SunIcon } from '@phosphor-icons/react'
import { isLocalMode } from '../services/localMode'
import { applyDark, initialDark } from '../lib/theme'

export interface NavItem { to: string; label: string; icon: ReactNode }

interface Props { title: string; brandIcon: ReactNode; nav: NavItem[]; children: ReactNode }

function storedUserName(): string {
  try {
    const user = JSON.parse(localStorage.getItem('user') || 'null') as { name?: string } | null
    return user?.name ?? ''
  } catch { return '' }
}

/** The app shell: header with brand, sections, dark-mode switch and (outside local mode) sign out. */
export default function Layout({ title, brandIcon, nav, children }: Props) {
  const navigate = useNavigate()
  const [dark, setDark] = useState(initialDark)
  const local = isLocalMode()
  const name = storedUserName()

  const toggleDark = () => { const next = !dark; setDark(next); applyDark(next, true) }
  const signOut = () => {
    localStorage.removeItem('authToken')
    localStorage.removeItem('user')
    navigate('/signin')
  }

  return (
    <div className="tm-shell">
      <a className="skip-link" href="#main">Skip to content</a>
      <header className="tm-header">
        <Link to="/" className="tm-brand">{brandIcon}<span>{title}</span></Link>
        <nav className="tm-nav" aria-label="Sections">
          {nav.map(n => (
            <NavLink key={n.to} to={n.to} end={n.to === '/'} className={({ isActive }) => `tm-nav-link${isActive ? ' tm-nav-active' : ''}`}>
              {n.icon} {n.label}
            </NavLink>
          ))}
        </nav>
        <div className="tm-user">
          <button type="button" className="tm-signout" onClick={toggleDark} aria-pressed={dark} aria-label={dark ? 'Use light mode' : 'Use dark mode'}>
            {dark ? <SunIcon aria-hidden="true" /> : <MoonIcon aria-hidden="true" />}
          </button>
          {!local && name && <span className="tm-user-name">{name}</span>}
          {!local && (
            <button type="button" className="tm-signout" onClick={signOut}><SignOutIcon aria-hidden="true" /> Sign out</button>
          )}
        </div>
      </header>
      <main id="main" className="tm-main">{children}</main>
    </div>
  )
}
