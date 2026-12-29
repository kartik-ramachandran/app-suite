/** Light or dark, remembered on this computer; follows the system until chosen. */
export type Theme = 'light' | 'dark'
const KEY = 'theme'

export function initialTheme(): Theme {
  const saved = localStorage.getItem(KEY)
  if (saved === 'light' || saved === 'dark') return saved
  return window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'
}

export function applyTheme(theme: Theme, remember = false): void {
  document.documentElement.classList.toggle('dark-mode', theme === 'dark')
  document.documentElement.style.colorScheme = theme
  if (remember) localStorage.setItem(KEY, theme)
}
