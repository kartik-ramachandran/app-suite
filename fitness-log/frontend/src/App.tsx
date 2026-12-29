import { Navigate, Route, Routes, useParams } from 'react-router-dom'
import type { ReactNode } from 'react'
import Layout from './components/Layout'
import SignIn from './pages/SignIn'
import FitnessPage from './pages/FitnessPage'
import { isLocalMode } from './services/localMode'
import { SECTIONS } from './app'

function Section() {
  const { section } = useParams()
  return SECTIONS.some(s => s === section) ? <FitnessPage /> : <Navigate to="/workouts" replace />
}

function RequireAuth({ children }: { children: ReactNode }) {
  const token = localStorage.getItem('authToken')
  if (!token) return <Navigate to="/signin" replace />
  return <Layout>{children}</Layout>
}

export default function App() {
  return (
    <Routes>
      <Route path="/signin" element={isLocalMode() ? <Navigate to="/workouts" replace /> : <SignIn />} />
      {/* One route for every section, so the page (and what it loaded) stays as you move between them. */}
      <Route path="/:section" element={<RequireAuth><Section /></RequireAuth>} />
      <Route path="*" element={<Navigate to="/workouts" replace />} />
    </Routes>
  )
}
