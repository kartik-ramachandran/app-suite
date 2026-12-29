import { Navigate, Route, Routes } from 'react-router-dom'
import type { ReactNode } from 'react'
import Layout from './components/Layout'
import SignIn from './pages/SignIn'
import ContractsPage from './pages/ContractsPage'
import { isLocalMode } from './services/localMode'

function RequireAuth({ children }: { children: ReactNode }) {
  const token = localStorage.getItem('authToken')
  if (!token) return <Navigate to="/signin" replace />
  return <Layout>{children}</Layout>
}

export default function App() {
  return (
    <Routes>
      <Route path="/signin" element={isLocalMode() ? <Navigate to="/contracts" replace /> : <SignIn />} />
      {/* One route, so opening a contract keeps the page (and the list) in place. */}
      <Route path="/contracts/:id?" element={<RequireAuth><ContractsPage /></RequireAuth>} />
      <Route path="*" element={<Navigate to="/contracts" replace />} />
    </Routes>
  )
}
