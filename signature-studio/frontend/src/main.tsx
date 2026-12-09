import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import '@phosphor-icons/web/regular/style.css'
import '@phosphor-icons/web/fill/style.css'
// suite design system: tokens + Open Sans (styles/tokens), then the page.
import './styles/tokens/colours.css'
import './styles/tokens/typography.css'
import './styles/tokens/spacing-radius.css'
import './styles/tokens/fonts.css'
import './app.css'
import App from './App'

createRoot(document.getElementById('root')!).render(<StrictMode><App /></StrictMode>)
