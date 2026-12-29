import { useEffect, useState } from 'react'
import Layout from './components/Layout'
import SignIn from './pages/SignIn'
import BackupPage from './pages/BackupPage'
import { isLocalMode } from './services/localMode'

export default function App() {
  const [signedIn, setSignedIn] = useState(() => isLocalMode() || !!localStorage.getItem('authToken'))
  useEffect(() => {
    const ended = () => setSignedIn(isLocalMode())
    window.addEventListener('session-ended', ended)
    return () => window.removeEventListener('session-ended', ended)
  }, [])
  if (!signedIn) return <SignIn onSignedIn={() => setSignedIn(true)} />
  return (
    <Layout onSignOut={() => setSignedIn(false)}>
      <BackupPage />
    </Layout>
  )
}
