/** Dark mode: follows the computer's setting until the person picks one; the choice is remembered. */
const KEY = 'darkMode'

export function initialDark(): boolean {
  const saved = localStorage.getItem(KEY)
  if (saved === '1') return true
  if (saved === '0') return false
  return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-color-scheme: dark)').matches
}

export function applyDark(on: boolean): void {
  document.body.classList.toggle('dark-mode', on)
  document.documentElement.style.colorScheme = on ? 'dark' : 'light'
}

export function rememberDark(on: boolean): void {
  localStorage.setItem(KEY, on ? '1' : '0')
}
