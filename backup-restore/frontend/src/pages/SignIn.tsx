import { useState } from 'react'
import type { FormEvent } from 'react'
import { Vault, WarningCircle } from '@phosphor-icons/react'
import { API_BASE } from '../services/api'

interface AuthResponse { token?: string; user?: unknown; error?: string; message?: string }

/**
 * Email/password sign-in, for running this app outside Atrium. Under Atrium the
 * app is in local mode and this page is never shown.
 */
export default function SignIn({ onSignedIn }: { onSignedIn: () => void }) {
  const [mode, setMode] = useState<'signin' | 'register'>('signin')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [name, setName] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError('')
    try {
      const res = await fetch(`${API_BASE}/auth/${mode === 'signin' ? 'login' : 'register'}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(mode === 'signin' ? { email, password } : { email, password, name }),
      })
      const data = (await res.json().catch(() => ({}))) as AuthResponse
      if (!res.ok || !data.token) throw new Error(data.error || data.message || 'Something went wrong — try again.')
      localStorage.setItem('authToken', data.token)
      localStorage.setItem('user', JSON.stringify(data.user ?? null))
      onSignedIn()
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Something went wrong — try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <main className="si-page">
      <form className="si-card" onSubmit={e => void submit(e)}>
        <div className="si-brand"><Vault weight="duotone" aria-hidden="true" /><h1>Backup &amp; Restore</h1></div>
        <div className="si-tabs" role="tablist">
          <button type="button" role="tab" aria-selected={mode === 'signin'} className={mode === 'signin' ? 'si-tab-active' : ''} onClick={() => { setMode('signin'); setError('') }}>Sign in</button>
          <button type="button" role="tab" aria-selected={mode === 'register'} className={mode === 'register' ? 'si-tab-active' : ''} onClick={() => { setMode('register'); setError('') }}>Create account</button>
        </div>
        {mode === 'register' && (
          <label className="ui-field"><span>Name</span><input value={name} onChange={e => setName(e.target.value)} autoComplete="name" required /></label>
        )}
        <label className="ui-field"><span>Email</span><input type="email" value={email} onChange={e => setEmail(e.target.value)} autoComplete="email" required /></label>
        <label className="ui-field">
          <span>Password</span>
          <input type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete={mode === 'register' ? 'new-password' : 'current-password'} required />
        </label>
        {error && <p className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /> {error}</p>}
        <button type="submit" className="ui-btn ui-btn-primary si-go" disabled={busy}>{busy ? 'Working…' : mode === 'signin' ? 'Sign in' : 'Create account'}</button>
      </form>
    </main>
  )
}
