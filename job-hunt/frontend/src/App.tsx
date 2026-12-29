import { Navigate, Route, Routes, useParams } from 'react-router-dom'
import type { ReactNode } from 'react'
import Layout from './components/Layout'
import SignIn from './pages/SignIn'
import JobHuntPage from './pages/JobHuntPage'
import { isLocalMode } from './services/localMode'

const SECTIONS = ['applications', 'cvs', 'ads', 'tailor', 'practice']

function Section() {
  const { section } = useParams()
  return section && SECTIONS.includes(section) ? <JobHuntPage /> : <Navigate to="/applications" replace />
}

function RequireAuth({ children }: { children: ReactNode }) {
  const token = localStorage.getItem('authToken')
  if (!token) return <Navigate to="/signin" replace />
  return <Layout>{children}</Layout>
}

export default function App() {
  return (
    <Routes>
      <Route path="/signin" element={isLocalMode() ? <Navigate to="/applications" replace /> : <SignIn />} />
      {/* One route for every section, so the page (and the lists it loaded) stays as you move between them. */}
      <Route path="/:section" element={<RequireAuth><Section /></RequireAuth>} />
      <Route path="*" element={<Navigate to="/applications" replace />} />
    </Routes>
  )
}
