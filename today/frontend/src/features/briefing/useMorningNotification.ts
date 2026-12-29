import { useCallback, useEffect, useState } from 'react'
import { getPendingNotification, markNotificationSeen, type PendingNotification } from './briefingApi'

const POLL_MS = 60_000
const SHOWN_KEY = 'today:notified'

/** Whether this browser (or Atrium window) can show system notifications at all. */
export function notificationsSupported(): boolean {
  return typeof window !== 'undefined' && 'Notification' in window
}

export function notificationPermission(): NotificationPermission | 'unsupported' {
  return notificationsSupported() ? Notification.permission : 'unsupported'
}

export async function askNotificationPermission(): Promise<NotificationPermission | 'unsupported'> {
  if (!notificationsSupported()) return 'unsupported'
  try { return await Notification.requestPermission() } catch { return Notification.permission }
}

/** A system notification for this id, once per browser: the banner stays until dismissed either way. */
function showSystemNotification(n: PendingNotification) {
  if (!notificationsSupported() || Notification.permission !== 'granted') return
  if (localStorage.getItem(SHOWN_KEY) === String(n.id)) return
  localStorage.setItem(SHOWN_KEY, String(n.id))
  try {
    const note = new Notification('Your day', { body: `${n.headline}. Open Today for the details.`, tag: `today-${n.day}` })
    note.onclick = () => { window.focus(); note.close() }
  } catch { /* some browsers only allow notifications from a service worker; the banner still shows */ }
}

/**
 * The morning notification. The service files it at the chosen time (there is
 * no bridge from an Atrium app to the desktop), and this hook picks it up:
 * while Today is open it checks every minute, so it becomes a system
 * notification (when allowed) and a banner; opened later, the banner is there.
 */
export function useMorningNotification() {
  const [pending, setPending] = useState<PendingNotification | null>(null)

  useEffect(() => {
    let stopped = false
    const check = async () => {
      try {
        const n = await getPendingNotification()
        if (stopped) return
        setPending(n)
        if (n) showSystemNotification(n)
      } catch { /* a missed check is retried on the next tick */ }
    }
    void check()
    const timer = window.setInterval(() => { void check() }, POLL_MS)
    return () => { stopped = true; window.clearInterval(timer) }
  }, [])

  const dismiss = useCallback(async () => {
    if (!pending) return
    setPending(null)
    try { await markNotificationSeen(pending.id) } catch { /* it simply shows again next time */ }
  }, [pending])

  return { pending, dismiss }
}
