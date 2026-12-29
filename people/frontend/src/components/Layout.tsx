import { useEffect, useState, type ReactNode } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { AddressBookIcon } from '@phosphor-icons/react/dist/csr/AddressBook'
import PhosphorIcon from './PhosphorIcon'
import { isLocalMode } from '../services/localMode'
import { applyDark, initialDark, rememberDark } from '../styles/theme'

interface StoredUser { name?: string }

function storedUser(): StoredUser | null {
  try {
    const parsed: unknown = JSON.parse(localStorage.getItem('user') || 'null')
    return parsed && typeof parsed === 'object' ? parsed as StoredUser : null
  } catch { return null }
}

export default function Layout({ children }: { children: ReactNode }) {
  const navigate = useNavigate()
  const user = storedUser()
  const [dark, setDark] = useState(initialDark)
  useEffect(() => { applyDark(dark) }, [dark])

  const toggleDark = () => { rememberDark(!dark); setDark(!dark) }
  const signOut = () => {
    localStorage.removeItem('authToken')
    localStorage.removeItem('user')
    navigate('/signin')
  }

  return (
    <div className="tm-shell">
      <header className="tm-header">
        <Link to="/" className="tm-brand">
          <AddressBookIcon size={24} weight="duotone" aria-hidden="true" />
          <span>People</span>
        </Link>
        <nav className="tm-nav" aria-label="Main" />
        <div className="tm-user">
          <button type="button" className="tm-theme" onClick={toggleDark} aria-pressed={dark}
            aria-label={dark ? 'Switch to light mode' : 'Switch to dark mode'} title={dark ? 'Light mode' : 'Dark mode'}>
            <PhosphorIcon className={`bi ${dark ? 'bi-sun' : 'bi-moon'}`} aria-hidden="true" />
          </button>
          {user?.name && !isLocalMode() && <span className="tm-user-name">{user.name}</span>}
          {!isLocalMode() && (
            <button type="button" className="tm-signout" onClick={signOut} title="Sign out">
              <PhosphorIcon className="bi bi-box-arrow-right" aria-hidden="true" /> Sign out
            </button>
          )}
        </div>
      </header>
      <main className="tm-main">{children}</main>
    </div>
  )
}
