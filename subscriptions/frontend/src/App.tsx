import { Navigate, Route, Routes } from 'react-router-dom'
import type { ReactNode } from 'react'
import { RepeatIcon } from '@phosphor-icons/react'
import Layout from './components/Layout'
import SignIn from './pages/SignIn'
import SubscriptionsPage from './features/SubscriptionsPage'
import { isLocalMode } from './services/localMode'

const TITLE = 'Subscriptions'
const brand = <RepeatIcon aria-hidden="true" />

function RequireAuth({ children }: { children: ReactNode }) {
  if (!localStorage.getItem('authToken')) return <Navigate to="/signin" replace />
  return <Layout title={TITLE} brandIcon={brand} nav={[{ to: '/', label: 'Subscriptions', icon: <RepeatIcon aria-hidden="true" /> }]}>{children}</Layout>
}

export default function App() {
  return (
    <Routes>
      <Route path="/signin" element={isLocalMode() ? <Navigate to="/" replace /> : <SignIn title={TITLE} tagline="Find and review the recurring charges in your bank statements." icon={brand} />} />
      <Route path="/" element={<RequireAuth><SubscriptionsPage /></RequireAuth>} />
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
