import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import api from '../../services/api'
import { chainFromApi, chainToApi } from './graph'
import type { ChainApiResponse, ExecutionResult } from './types'
import type { ChainGraph } from './useChainGraph'

const NAME_REQUIRED = 'Workflow name is required'

/** The saved side of a chain: its name and details, loading, saving and test runs. */
export function useChainDocument(id: string | undefined, graph: ChainGraph, showToast: (message: string) => void) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const { load: loadGraph } = graph

  const [name, setNameState] = useState('')
  const [description, setDescription] = useState('')
  const [category, setCategory] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [executeInput, setExecuteInput] = useState('')
  const [executing, setExecuting] = useState(false)
  const [executionResult, setExecutionResult] = useState<ExecutionResult | null>(null)

  const setName = (value: string) => {
    setNameState(value)
    if (error === NAME_REQUIRED) setError(null)
  }

  /** Name an untitled chain; an existing name is kept. */
  const suggestName = useCallback((title: string) => setNameState(current => current || title), [])

  const load = useCallback(async (chainId: string) => {
    try {
      const { data: chain } = await api.get<ChainApiResponse>(`/chains/${chainId}`)
      setNameState(chain.name)
      setDescription(chain.description || '')
      setCategory(chain.category || '')
      loadGraph(chainFromApi(chain))
    } catch {
      setError('Failed to load workflow')
    }
  }, [loadGraph])

  useEffect(() => {
    if (id) void load(id)
  }, [id, load])

  const save = async () => {
    setError(null)
    if (!name.trim()) {
      setError(NAME_REQUIRED)
      return
    }
    try {
      setSaving(true)
      const data = { name, description, category, ...chainToApi(graph) }
      if (id) {
        await api.put(`/chains/${id}`, data)
        showToast(t('chains.saved'))
      } else {
        const response = await api.post<{ id: number }>('/chains', data)
        showToast(t('chains.saved'))
        navigate(`/chain-builder/${response.data.id}`)
      }
    } catch {
      setError('Failed to save workflow')
    } finally {
      setSaving(false)
    }
  }

  const execute = async () => {
    if (!id) {
      setError('Save the workflow first before executing')
      return
    }
    try {
      setExecuting(true)
      setExecutionResult(null)
      const response = await api.post<ExecutionResult>(`/chains/${id}/execute`, { input: executeInput })
      setExecutionResult(response.data)
    } catch (err: unknown) {
      const message = (err as { response?: { data?: { message?: string } } } | null)?.response?.data?.message
      setError(message || 'Failed to execute workflow')
    } finally {
      setExecuting(false)
    }
  }

  return {
    name, setName, suggestName, description, setDescription, category, setCategory,
    error, setError, saving, save,
    executeInput, setExecuteInput, executing, executionResult, execute,
  }
}

export type ChainDocument = ReturnType<typeof useChainDocument>
