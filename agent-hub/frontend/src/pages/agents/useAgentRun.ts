import { useState } from 'react'
import { apiFetch } from '../../services/api'
import { streamLines } from '../../utils/streamLines'
import type { StreamStep } from './types'

/** The event on one line of an agent run stream, or null for anything else (blank, malformed). */
export function parseStreamStep(line: string): StreamStep | null {
  const text = line.trim()
  if (!text.startsWith('data: ')) return null
  try {
    return JSON.parse(text.slice(6)) as StreamStep
  } catch {
    return null
  }
}

/** The inline tester on an agent card: one open at a time, streaming its steps and final output. */
export function useAgentRun() {
  const [testAgentId, setTestAgentId] = useState<number | null>(null)
  const [runningId, setRunningId] = useState<number | null>(null)
  const [input, setInput] = useState('')
  const [output, setOutput] = useState('')
  const [steps, setSteps] = useState<StreamStep[]>([])

  /** Open the tester on an agent, or close it if it is already open there. */
  const toggleTest = (agentId: number) => {
    setTestAgentId(testAgentId === agentId ? null : agentId)
    setInput('')
    setOutput('')
  }

  const run = async () => {
    if (!testAgentId || !input.trim()) return
    setRunningId(testAgentId)
    setOutput('')
    setSteps([])
    try {
      const resp = await apiFetch(`/agents/${testAgentId}/run/stream`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ input }),
      })
      if (!resp.ok || !resp.body) {
        setOutput('Request failed')
        return
      }
      for await (const line of streamLines(resp.body)) {
        const step = parseStreamStep(line)
        if (!step) continue
        if (step.type === 'done') setOutput(step.finalOutput || '')
        else if (step.type === 'error') setOutput(`Error: ${step.content}`)
        else setSteps(prev => [...prev, step])
      }
    } catch {
      setOutput('Streaming failed. Check backend.')
    } finally {
      setRunningId(null)
    }
  }

  return { testAgentId, toggleTest, runningId, input, setInput, output, steps, run }
}

export type AgentRun = ReturnType<typeof useAgentRun>
