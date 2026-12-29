/** Dark mode: body.dark-mode, remembered per app, following the system until chosen. */
const KEY = 'atrium.darkMode'

export function initialDark(): boolean {
  try {
    const saved = localStorage.getItem(KEY)
    if (saved === '1' || saved === '0') return saved === '1'
  } catch { /* private mode */ }
  return window.matchMedia?.('(prefers-color-scheme: dark)').matches ?? false
}

export function applyDark(on: boolean, remember = false): void {
  document.body.classList.toggle('dark-mode', on)
  document.documentElement.style.colorScheme = on ? 'dark' : 'light'
  if (remember) { try { localStorage.setItem(KEY, on ? '1' : '0') } catch { /* private mode */ } }
}
