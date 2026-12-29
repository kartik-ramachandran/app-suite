import { Navigate, Route, Routes } from 'react-router-dom'
import type { ReactNode } from 'react'
import { ChartBarIcon, CurrencyDollarIcon } from '@phosphor-icons/react'
import Layout from './components/Layout'
import SignIn from './pages/SignIn'
import UsagePage from './features/UsagePage'
import PricesPage from './features/PricesPage'
import { isLocalMode } from './services/localMode'

const TITLE = 'AI Usage'
const brand = <ChartBarIcon aria-hidden="true" />
const nav = [
  { to: '/', label: 'Usage', icon: <ChartBarIcon aria-hidden="true" /> },
  { to: '/prices', label: 'Prices', icon: <CurrencyDollarIcon aria-hidden="true" /> },
]

function RequireAuth({ children }: { children: ReactNode }) {
  if (!localStorage.getItem('authToken')) return <Navigate to="/signin" replace />
  return <Layout title={TITLE} brandIcon={brand} nav={nav}>{children}</Layout>
}

export default function App() {
  return (
    <Routes>
      <Route path="/signin" element={isLocalMode() ? <Navigate to="/" replace /> : <SignIn title={TITLE} tagline="Tokens and estimated cost of the AI calls your Atrium apps make." icon={brand} />} />
      <Route path="/" element={<RequireAuth><UsagePage /></RequireAuth>} />
      <Route path="/prices" element={<RequireAuth><PricesPage /></RequireAuth>} />
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
