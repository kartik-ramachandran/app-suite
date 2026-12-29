import PhosphorIcon from '../components/PhosphorIcon'
import { useEffect, useRef, useState } from 'react'
import { useNavigate, useLocation } from 'react-router-dom'
import api from '../services/api'

type Status = 'loading' | 'success' | 'error'

function initialState(search: string): { status: Status; message: string; code: string | null } {
  const params = new URLSearchParams(search)
  const code = params.get('code')
  const error = params.get('error')
  if (error) return { status: 'error', message: error === 'access_denied' ? 'Calendar access was denied.' : `OAuth error: ${error}`, code: null }
  if (!code) return { status: 'error', message: 'No authorization code received.', code: null }
  return { status: 'loading', message: '', code }
}

export default function CalendarOAuthCallback() {
  const location = useLocation()
  const navigate = useNavigate()
  const [initial] = useState(() => initialState(location.search))
  const [status, setStatus] = useState<Status>(initial.status)
  const [message, setMessage] = useState(initial.message)
  // The authorization code is single-use; never redeem it twice.
  const started = useRef(false)

  useEffect(() => {
    if (started.current || !initial.code) return
    started.current = true
    // Keep the code out of history once read.
    window.history.replaceState(null, '', location.pathname)

    const provider = location.pathname.includes('microsoft') ? 'microsoft' : 'google'
    api.post(`/calendar/callback/${provider}`, { code: initial.code })
      .then(() => {
        setStatus('success')
        setTimeout(() => navigate('/calendar', { replace: true }), 1500)
      })
      .catch((e: { response?: { data?: { message?: string } } }) => {
        setStatus('error')
        setMessage(e.response?.data?.message ?? 'Failed to connect calendar.')
      })
  }, [initial.code, location.pathname, navigate])
  return (
    <div style={{ minHeight: '100vh', display: 'flex', alignItems: 'center', justifyContent: 'center', background: 'var(--bg-primary)' }}>
      <div style={{ textAlign: 'center', padding: '40px 32px', maxWidth: 360 }}>
        {status === 'loading' && (
          <>
            <div className="spinner" style={{ width: 36, height: 36, borderWidth: 3, margin: '0 auto 16px' }} />
            <div style={{ fontSize: 16, fontWeight: 600, marginBottom: 6 }}>Connecting your calendar…</div>
            <div style={{ fontSize: 13, color: 'var(--text-muted)' }}>Exchanging tokens and syncing events.</div>
          </>
        )}
        {status === 'success' && (
          <>
            <div style={{ width: 56, height: 56, borderRadius: '50%', background: '#22c55e15', display: 'flex', alignItems: 'center', justifyContent: 'center', margin: '0 auto 16px' }}>
              <PhosphorIcon className="bi bi-check-circle-fill" style={{ fontSize: 28, color: '#22c55e' }} />
            </div>
            <div style={{ fontSize: 16, fontWeight: 600, marginBottom: 6 }}>Calendar connected!</div>
            <div style={{ fontSize: 13, color: 'var(--text-muted)' }}>Redirecting to your calendar…</div>
          </>
        )}
        {status === 'error' && (
          <>
            <div style={{ width: 56, height: 56, borderRadius: '50%', background: '#ef444415', display: 'flex', alignItems: 'center', justifyContent: 'center', margin: '0 auto 16px' }}>
              <PhosphorIcon className="bi bi-x-circle-fill" style={{ fontSize: 28, color: '#ef4444' }} />
            </div>
            <div style={{ fontSize: 16, fontWeight: 600, marginBottom: 8 }}>Connection failed</div>
            <div style={{ fontSize: 13, color: 'var(--text-muted)', marginBottom: 20 }}>{message}</div>
            <button className="btn btn-primary" style={{ fontSize: 13 }} onClick={() => navigate('/calendar', { replace: true })}>
              Back to Calendar
            </button>
          </>
        )}
      </div>
    </div>
  )
}
