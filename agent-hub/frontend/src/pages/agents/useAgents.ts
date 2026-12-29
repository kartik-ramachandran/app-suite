import { useCallback, useEffect, useState } from 'react'
import api, {
  createAgent, createAgentFromPersona, createAgentFromPrompt, deleteAgent, getAgents, getPublicAgents, updateAgent,
} from '../../services/api'
import { toPayload } from './agentForm'
import type { AgentTemplate } from './catalog'
import type { Agent, AgentForm, PersonaOption, PublicAgentTemplate } from './types'

const asList = (data: unknown): PersonaOption[] => (Array.isArray(data) ? data : [])

/** The user's agents, community templates and personas, and everything that changes the agent list. */
export function useAgents(showToast: (message: string) => void) {
  const [agents, setAgents] = useState<Agent[]>([])
  /** Names in the last fetched list, for marking gallery templates as installed. */
  const [installedNames, setInstalledNames] = useState<Set<string>>(new Set())
  const [publicAgents, setPublicAgents] = useState<PublicAgentTemplate[]>([])
  const [personas, setPersonas] = useState<PersonaOption[]>([])
  const [loading, setLoading] = useState(true)
  /** Name of the template being installed. */
  const [installing, setInstalling] = useState<string | null>(null)

  const fetchAgents = useCallback(async () => {
    setLoading(true)
    try {
      const r = await getAgents()
      setAgents(r.data)
      setInstalledNames(new Set(r.data.map((a: Agent) => a.name)))
    } catch {
      setAgents([])
    } finally {
      setLoading(false)
    }
  }, [])

  const fetchPublicAgents = useCallback(async () => {
    try {
      const r = await getPublicAgents()
      setPublicAgents(r.data)
    } catch {
      setPublicAgents([])
    }
  }, [])

  const fetchPersonas = useCallback(async () => {
    try {
      const [owned, templates] = await Promise.all([api.get('/personas'), api.get('/personas/templates')])
      const merged = [...asList(owned.data), ...asList(templates.data)]
      setPersonas(merged.filter((persona, index) => merged.findIndex(p => p.id === persona.id) === index))
    } catch {
      setPersonas([])
    }
  }, [])

  useEffect(() => {
    void fetchAgents()
    void fetchPublicAgents()
    void fetchPersonas()
  }, [fetchAgents, fetchPublicAgents, fetchPersonas])

  /** Run a change, refresh the list and say how it went. Resolves to whether it worked. */
  const change = async (action: () => Promise<unknown>, done: string, failed: string) => {
    try {
      await action()
      await fetchAgents()
      showToast(done)
      return true
    } catch {
      showToast(failed)
      return false
    }
  }

  const save = (form: AgentForm, editingId: number | null) => change(
    () => editingId ? updateAgent(editingId, toPayload(form)) : createAgent(toPayload(form)),
    editingId ? 'Agent updated' : 'Agent created',
    'Failed to save',
  )

  const createFromPrompt = (promptId: string) =>
    change(() => createAgentFromPrompt(promptId), 'Agent blueprint created from prompt', 'Failed to create from prompt')

  const createFromPersona = (personaId: number) =>
    change(() => createAgentFromPersona(personaId), 'Agent blueprint created from persona', 'Failed to create from persona')

  const remove = async (id: number) => {
    try {
      await deleteAgent(id)
      setAgents(prev => prev.filter(a => a.id !== id))
      showToast('Agent deleted')
      return true
    } catch {
      showToast('Failed to delete')
      return false
    }
  }

  /** Create an agent from a gallery template, with a daily job for it. */
  const install = async (template: AgentTemplate, model: string) => {
    setInstalling(template.name)
    const { name, description, instructions, enabledTools, temperature, maxIterations } = template
    await change(async () => {
      const res = await createAgent({
        name, description, instructions, model, temperature, maxIterations,
        enabledTools: JSON.stringify(enabledTools),
        toolPermissions: JSON.stringify(Object.fromEntries(enabledTools.map(id => [id, 'always_allow']))),
      })
      try {
        await api.post('/jobs', { name, agentType: 'agent', input: `${res.data.id}:`, schedule: 'daily', hour: 9, dayOfWeek: 1 })
      } catch { /* job creation is best-effort */ }
    }, `"${name}" installed — a job was created for it`, 'Install failed')
    setInstalling(null)
  }

  return {
    agents, installedNames, publicAgents, personas, loading, installing,
    save, createFromPrompt, createFromPersona, remove, install,
  }
}
