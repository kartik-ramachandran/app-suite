import { useCallback, useState } from 'react'
import api, { apiOrigin } from '../../services/api'
import { responseField } from '../../utils/errors'

/** The A2A tab: the public agent card and the live task tester. */
export function useA2A() {
  const [card, setCard] = useState<Record<string, unknown> | null>(null)
  const [cardLoading, setCardLoading] = useState(false)
  const [skill, setSkill] = useState('generate-prompt')
  const [input, setInput] = useState('')
  /** Agent or chain id, for the skills that need one. */
  const [targetId, setTargetId] = useState('')
  const [running, setRunning] = useState(false)
  const [result, setResult] = useState('')

  const fetchCard = useCallback(async () => {
    setCardLoading(true)
    try {
      // Served at the server root, not under /api.
      const r = await fetch(`${apiOrigin}/.well-known/agent.json`)
      setCard(await r.json())
    } catch {
      setCard(null)
    } finally {
      setCardLoading(false)
    }
  }, [])

  const sendTask = async () => {
    if (!input.trim()) return
    setRunning(true)
    setResult('')
    try {
      const { data } = await api.post('/a2a/tasks', {
        skillId: skill,
        message: { parts: [{ text: input }] },
        ...(skill === 'run-agent' && targetId ? { parameters: { agentId: targetId } } : {}),
      })
      setResult(data.artifacts?.[0]?.parts?.[0]?.text ?? JSON.stringify(data, null, 2))
    } catch (e: unknown) {
      setResult(responseField(e, 'error') ?? 'Request failed')
    } finally {
      setRunning(false)
    }
  }

  return { card, cardLoading, fetchCard, skill, setSkill, input, setInput, targetId, setTargetId, running, result, sendTask }
}

export type A2A = ReturnType<typeof useA2A>
