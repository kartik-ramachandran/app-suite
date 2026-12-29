import { useEffect, useState } from 'react'
import api from '../services/api'

/**
 * The AI models offered in model pickers.
 *
 * The live list comes from the backend (`GET /api/prompts/models`), which
 * reports the models of every provider that is actually configured on this
 * server — Azure OpenAI deployment, OpenAI, Bedrock, Ollama. This file is the
 * single fallback used while that loads, or when it fails; keep it in step with
 * the defaults in backend appsettings.example.json.
 */
export interface ModelOption {
  provider: string
  model: string
}

export const FALLBACK_MODELS: ModelOption[] = [
  { provider: 'AzureOpenAI', model: 'gpt-5.6-sol' },
  { provider: 'OpenAI', model: 'gpt-5.4' },
  { provider: 'OpenAI', model: 'gpt-5' },
  { provider: 'OpenAI', model: 'gpt-4.1' },
  { provider: 'OpenAI', model: 'gpt-4.1-mini' },
  { provider: 'AmazonBedrock', model: 'au.anthropic.claude-sonnet-4-6' },
]

/** Default when nothing is configured or chosen yet. Empty lets the server pick its preferred provider. */
export const DEFAULT_MODEL = ''

let cached: Promise<ModelOption[]> | null = null

/** Fetch (once per page load) the models the server can actually run. */
export function fetchAvailableModels(): Promise<ModelOption[]> {
  if (!cached) {
    cached = api.get<ModelOption[]>('/prompts/models')
      .then(res => (Array.isArray(res.data) && res.data.length ? res.data : FALLBACK_MODELS))
      .catch(() => {
        cached = null // try again next time
        return FALLBACK_MODELS
      })
  }
  return cached
}

/** Model options for a picker: the fallback list at first, then the server's. */
export function useAvailableModels(): ModelOption[] {
  const [models, setModels] = useState<ModelOption[]>(FALLBACK_MODELS)
  useEffect(() => {
    let alive = true
    fetchAvailableModels().then(list => { if (alive) setModels(list) })
    return () => { alive = false }
  }, [])
  return models
}

/** Group options by provider, preserving order — for <optgroup> rendering. */
export function groupByProvider(models: ModelOption[]): [string, string[]][] {
  const groups = new Map<string, string[]>()
  for (const { provider, model } of models) {
    const list = groups.get(provider) ?? []
    if (!list.includes(model)) list.push(model)
    groups.set(provider, list)
  }
  return [...groups.entries()]
}
