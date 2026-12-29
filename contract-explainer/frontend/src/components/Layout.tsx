import { useState } from 'react'
import type { ReactNode } from 'react'
import { Link, NavLink, useNavigate } from 'react-router-dom'
import PhosphorIcon from './PhosphorIcon'
import { LayoutContext, type Breadcrumb } from './layoutContext'
import { isLocalMode } from '../services/localMode'
import { applyTheme, initialTheme, type Theme } from '../services/theme'
import { APP } from '../app'

export default function Layout({ children }: { children: ReactNode }) {
  const [breadcrumbs, setBreadcrumbs] = useState<Breadcrumb[]>([])
  const [theme, setTheme] = useState<Theme>(initialTheme)
  const navigate = useNavigate()
  const user = (() => {
    try { return JSON.parse(localStorage.getItem('user') || 'null') as { name?: string } | null } catch { return null }
  })()

  const signOut = () => {
    localStorage.removeItem('authToken')
    localStorage.removeItem('user')
    navigate('/signin')
  }

  const toggleTheme = () => {
    const next: Theme = theme === 'dark' ? 'light' : 'dark'
    applyTheme(next, true)
    setTheme(next)
  }

  return (
    <LayoutContext.Provider value={{ setBreadcrumbs }}>
      <div className="tm-shell">
        <a href="#main" className="tm-skip">Skip to content</a>
        <header className="tm-header">
          <Link to={APP.nav[0].to} className="tm-brand">
            <PhosphorIcon className={`bi ${APP.icon}`} />
            <span>{APP.title}</span>
          </Link>
          <nav className="tm-nav" aria-label="Main">
            {APP.nav.map(n => (
              <NavLink key={n.to} to={n.to} className={({ isActive }) => `tm-nav-link${isActive ? ' tm-nav-active' : ''}`}>
                <PhosphorIcon className={`bi ${n.icon}`} /> {n.label}
              </NavLink>
            ))}
          </nav>
          <div className="tm-user">
            <button type="button" className="tm-signout" onClick={toggleTheme}
              aria-label={theme === 'dark' ? 'Use the light theme' : 'Use the dark theme'} aria-pressed={theme === 'dark'}>
              <PhosphorIcon className={`bi ${theme === 'dark' ? 'bi-sun' : 'bi-moon'}`} />
            </button>
            {user?.name && !isLocalMode() && <span className="tm-user-name">{user.name}</span>}
            {!isLocalMode() && (
              <button type="button" className="tm-signout" onClick={signOut}>
                <PhosphorIcon className="bi bi-box-arrow-right" /> Sign out
              </button>
            )}
          </div>
        </header>
        {breadcrumbs.length > 0 && (
          <nav className="tm-crumbs" aria-label="Breadcrumb">
            {breadcrumbs.map((c, i) => (
              <span key={i} className="tm-crumb">
                {c.path ? <Link to={c.path}>{c.label}</Link> : <span aria-current="page">{c.label}</span>}
                {i < breadcrumbs.length - 1 && <PhosphorIcon className="bi bi-chevron-right" />}
              </span>
            ))}
          </nav>
        )}
        <main id="main" className="tm-main">{children}</main>
      </div>
    </LayoutContext.Provider>
  )
}
