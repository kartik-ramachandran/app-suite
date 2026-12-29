import { useState, type FormEvent, type ReactNode } from 'react'
import { useNavigate } from 'react-router-dom'
import axios from 'axios'

/**
 * Email/password sign-in and registration, used only when the app runs
 * outside Atrium's local mode. Raw axios: auth endpoints skip CSRF, and a 401
 * here must not trigger the api client's refresh-and-redirect.
 */
export default function SignIn({ title, tagline, icon }: { title: string; tagline: string; icon: ReactNode }) {
  const navigate = useNavigate()
  const [mode, setMode] = useState<'signin' | 'register'>('signin')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [name, setName] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const baseUrl: string = import.meta.env.VITE_API_BASE_URL || '/api'

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError('')
    try {
      const url = mode === 'signin' ? `${baseUrl}/auth/login` : `${baseUrl}/auth/register`
      const body = mode === 'signin' ? { email, password } : { email, password, name }
      const { data } = await axios.post<{ token: string; user: unknown }>(url, body)
      localStorage.setItem('authToken', data.token)
      localStorage.setItem('user', JSON.stringify(data.user))
      navigate('/')
    } catch (err: unknown) {
      const res = (err as { response?: { data?: { error?: string; message?: string } } }).response
      setError(res?.data?.error || res?.data?.message || 'Something went wrong. Try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="si-page">
      <form className="si-card" onSubmit={submit}>
        <div className="si-brand">{icon}<h1>{title}</h1></div>
        <p className="si-tag">{tagline}</p>
        <div className="si-tabs" role="group" aria-label="Sign in or create an account">
          <button type="button" aria-pressed={mode === 'signin'} onClick={() => setMode('signin')}>Sign in</button>
          <button type="button" aria-pressed={mode === 'register'} onClick={() => setMode('register')}>Create account</button>
        </div>
        {mode === 'register' && (
          <label className="si-field"><span>Name</span><input value={name} onChange={e => setName(e.target.value)} autoComplete="name" /></label>
        )}
        <label className="si-field"><span>Email</span><input type="email" value={email} onChange={e => setEmail(e.target.value)} autoComplete="email" required /></label>
        <label className="si-field"><span>Password</span><input type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete={mode === 'signin' ? 'current-password' : 'new-password'} required /></label>
        {error && <div className="si-error" role="alert">{error}</div>}
        <button className="si-go" type="submit" disabled={busy}>{busy ? 'One moment…' : mode === 'signin' ? 'Sign in' : 'Create account'}</button>
      </form>
    </div>
  )
}
