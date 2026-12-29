import { useCallback, useEffect, useState } from 'react'
import api from '../../services/api'
import type { Session } from './types'

/** The saved chats in the sidebar. */
export function useChatSessions() {
  const [sessions, setSessions] = useState<Session[]>([])

  const reload = useCallback(() =>
    api.get<Session[]>('/agentchat/sessions').then(res => setSessions(res.data)).catch(() => { /* keep the old list */ }), [])

  useEffect(() => { void reload() }, [reload])

  // Failures are not reported: the reloaded list shows what really happened.
  const rename = (sessionId: string, title: string) =>
    api.patch(`/agentchat/sessions/${sessionId}/rename`, { title }).catch(() => undefined)
  const remove = (sessionId: string) =>
    api.delete(`/agentchat/sessions/${sessionId}`).catch(() => undefined)

  return { sessions, reload, rename, remove }
}
