import { Navigate, Route, Routes } from 'react-router-dom'
import type { ReactNode } from 'react'
import { ReceiptIcon } from '@phosphor-icons/react'
import Layout from './components/Layout'
import SignIn from './pages/SignIn'
import TaxPackPage from './features/TaxPackPage'
import { isLocalMode } from './services/localMode'

const TITLE = 'Tax Pack'
const brand = <ReceiptIcon aria-hidden="true" />

function RequireAuth({ children }: { children: ReactNode }) {
  if (!localStorage.getItem('authToken')) return <Navigate to="/signin" replace />
  return <Layout title={TITLE} brandIcon={brand} nav={[{ to: '/', label: 'Tax pack', icon: <ReceiptIcon aria-hidden="true" /> }]}>{children}</Layout>
}

export default function App() {
  return (
    <Routes>
      <Route path="/signin" element={isLocalMode() ? <Navigate to="/" replace /> : <SignIn title={TITLE} tagline="Your year's spending as categorised totals for your accountant." icon={brand} />} />
      <Route path="/" element={<RequireAuth><TaxPackPage /></RequireAuth>} />
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
