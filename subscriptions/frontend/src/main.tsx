import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import './styles/SuiteTheme.css'
import './index.css'
import App from './App.tsx'
import { bootstrapLocalMode } from './services/localMode'
import { applyDark, initialDark } from './lib/theme'

applyDark(initialDark())

// Local mode (no sign-in): get the owner session before the first render so
// the route guards see it. Does nothing when local mode is off.
void bootstrapLocalMode().finally(() => {
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <BrowserRouter>
        <App />
      </BrowserRouter>
    </StrictMode>,
  )
})
