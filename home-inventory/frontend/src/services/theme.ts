// Dark mode: the class goes on <html> (where the design tokens live, so every
// token that refers to another follows it) and on <body> (the suite's convention).
// The choice is kept per app; with none saved, the system setting decides.
const KEY = 'theme'

export function isDark(): boolean {
  const saved = localStorage.getItem(KEY)
  if (saved === 'dark') return true
  if (saved === 'light') return false
  return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-color-scheme: dark)').matches
}

export function applyTheme(dark: boolean = isDark()): void {
  document.documentElement.classList.toggle('dark-mode', dark)
  document.body.classList.toggle('dark-mode', dark)
  document.documentElement.style.colorScheme = dark ? 'dark' : 'light'
}

export function setDark(dark: boolean): void {
  localStorage.setItem(KEY, dark ? 'dark' : 'light')
  applyTheme(dark)
}
