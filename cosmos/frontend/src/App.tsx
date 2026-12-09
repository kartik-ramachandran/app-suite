import { Navigate, Route, Routes } from 'react-router-dom'
import type { ReactNode } from 'react'
import AppShell from './components/AppShell'
import StandaloneSignIn from './pages/StandaloneSignIn'
import CosmosPage from './pages/Cosmos'
import { isLocalMode } from './services/localMode'

// ?embed=1: Atrium shows Cosmos inside its own Settings, so this app's header is
// left out (remembered for the session, since links inside drop the query).
const embedded = (() => {
  try {
    if (new URLSearchParams(window.location.search).get('embed') === '1') sessionStorage.setItem('cosmos.embed', '1')
    return sessionStorage.getItem('cosmos.embed') === '1'
  } catch { return false }
})()
if (embedded) document.documentElement.classList.add('cosmos-embedded')

function RequireAuth({ children }: { children: ReactNode }) {
  const token = localStorage.getItem('authToken')
  if (!token) return <Navigate to="/signin" replace />
  return embedded ? <div className="cosmos-embed-root">{children}</div> : <AppShell>{children}</AppShell>
}

export default function App() {
  return (
    <Routes>
      <Route path="/signin" element={isLocalMode() ? <Navigate to="/cosmos" replace /> : <StandaloneSignIn />} />
      <Route path="/cosmos" element={<RequireAuth><CosmosPage /></RequireAuth>} />
      <Route path="*" element={<Navigate to="/cosmos" replace />} />
    </Routes>
  )
}
