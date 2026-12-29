import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './styles/SuiteTheme.css'
import './index.css'
import App from './App'
import { bootstrapLocalMode } from './services/localMode'
import { applyTheme, storedTheme } from './services/theme'

applyTheme(storedTheme())

// Local mode (no sign-in): get the owner session before the first render.
// Does nothing when local mode is off.
void bootstrapLocalMode().finally(() => {
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <App />
    </StrictMode>,
  )
})
