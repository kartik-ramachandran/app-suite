// "Test the connection" for the guided setup and Settings: one tiny real
// request to the AI service someone just set up, so they know it works
// before they rely on it — and, when it doesn't, what went wrong in everyday
// words and what to do next.

const ASK = 'Reply with just the word: ready'
const TIMEOUT_MS = 60000

/**
 * @param {object} ai  provider settings: preferred, keys, models, endpoints
 * @param {{ localClaude: { ready: boolean, url: string, key: string, state: object } }} ctx
 * @returns {Promise<{ ok: boolean, reply?: string, text?: string, next?: { label: string, url?: string, step?: string } }>}
 */
async function testAi(ai, { localClaude }) {
  const p = ai.preferred
  try {
    if (p === 'ClaudeLocal') {
      const st = localClaude.state
      if (!st.installed) return fail('Claude Code isn’t installed on this computer yet.', { label: 'Get Claude Code', url: 'https://claude.com/claude-code' })
      if (!st.signedIn) return fail('Claude Code is installed but not signed in. Open Claude Code once and sign in, then test again.')
      if (!localClaude.ready) return fail('Atrium couldn’t start its link to Claude Code. Close Atrium and open it again.')
      const r = await post(`${localClaude.url}/v1/messages`, { 'x-api-key': localClaude.key, 'anthropic-version': '2023-06-01' },
        { model: 'claude-haiku-5-5', max_tokens: 20, messages: [{ role: 'user', content: ASK }] })
      return ok(text(r.content))
    }
    if (p === 'Claude') {
      if (!ai.anthropicKey) return fail('Add your Claude API key first.')
      const r = await post('https://api.anthropic.com/v1/messages', { 'x-api-key': ai.anthropicKey, 'anthropic-version': '2023-06-01' },
        { model: ai.anthropicModel || 'claude-sonnet-5-5', max_tokens: 20, messages: [{ role: 'user', content: ASK }] })
      return ok(text(r.content))
    }
    if (p === 'OpenAI') {
      if (!ai.openaiKey) return fail('Add your OpenAI API key first.')
      const r = await post('https://api.openai.com/v1/chat/completions', { Authorization: `Bearer ${ai.openaiKey}` },
        { model: ai.openaiModel || 'gpt-4o', messages: [{ role: 'user', content: ASK }] })
      return ok(r.choices?.[0]?.message?.content)
    }
    if (p === 'Azure') {
      if (!ai.azureEndpoint || !ai.azureKey) return fail('Add your Azure endpoint and key first.')
      if (!ai.azureDeployment) return fail('Add your deployment name — it’s the name you gave the model in Azure.')
      const base = ai.azureEndpoint.replace(/\/+$/, '')
      const r = await post(`${base}/openai/deployments/${encodeURIComponent(ai.azureDeployment)}/chat/completions?api-version=2024-10-21`, { 'api-key': ai.azureKey },
        { messages: [{ role: 'user', content: ASK }] })
      return ok(r.choices?.[0]?.message?.content)
    }
    if (p === 'Ollama') {
      const base = (ai.ollamaUrl || 'http://localhost:11434').replace(/\/+$/, '')
      const r = await post(`${base}/api/chat`, {}, { model: ai.ollamaModel || 'llama3.2', stream: false, messages: [{ role: 'user', content: ASK }] })
      return ok(r.message?.content)
    }
    return fail('Choose how Atrium should connect first.')
  } catch (err) {
    return explain(err, p, ai)
  }
}

const ok = reply => ({ ok: true, reply: String(reply || '').trim().slice(0, 80) || 'ready' })
const fail = (text, next) => ({ ok: false, text, next })
const text = content => (Array.isArray(content) ? content.map(b => b.text || '').join('') : '')

async function post(url, headers, body) {
  let res
  try {
    res = await fetch(url, {
      method: 'POST', headers: { 'Content-Type': 'application/json', ...headers }, body: JSON.stringify(body),
      signal: AbortSignal.timeout(TIMEOUT_MS),
    })
  } catch (err) {
    const e = new Error(err.name === 'TimeoutError' ? 'timeout' : 'network')
    e.kind = e.message
    throw e
  }
  const raw = await res.text()
  let json = null
  try { json = JSON.parse(raw) } catch { /* not JSON */ }
  if (!res.ok) {
    const e = new Error(json?.error?.message || json?.error || raw.slice(0, 200) || `HTTP ${res.status}`)
    e.status = res.status
    e.kind = json?.error?.type || json?.error?.code || ''
    throw e
  }
  return json || {}
}

/** Why it failed, in everyday words, and the next thing to do. */
function explain(err, provider, ai) {
  const m = `${err.message} ${err.kind || ''}`
  const where = {
    Claude: { label: 'Open the Claude console', url: 'https://console.anthropic.com/settings/keys' },
    OpenAI: { label: 'Open your OpenAI keys', url: 'https://platform.openai.com/api-keys' },
    Azure: { label: 'Open the Azure portal', url: 'https://portal.azure.com' },
  }[provider]
  if (err.kind === 'network') {
    if (provider === 'Ollama') return fail('Ollama isn’t running on this computer. Open the Ollama app (or run “ollama serve”), then test again.', { label: 'Get Ollama', url: 'https://ollama.com/download' })
    return fail('Couldn’t reach the AI service. Check this computer is online, then test again.')
  }
  if (err.kind === 'timeout') return fail('The AI service didn’t answer in time. Try again in a moment.')
  if (err.status === 401 || err.status === 403 || /invalid.*key|authentication|unauthori/i.test(m)) {
    return fail('That key wasn’t accepted. Check you copied all of it — no spaces at either end — or make a new one.', where)
  }
  if (err.status === 429 || /insufficient_quota|credit|billing|quota/i.test(m)) {
    return fail(/quota|credit|billing/i.test(m)
      ? 'Your account has no credit left for the AI service. Add a payment method or credit, then test again.'
      : 'The AI service is busy or you’ve hit a limit. Wait a minute and test again.', where)
  }
  if (err.status === 404 || /model.*not found|does not exist|DeploymentNotFound|not_found/i.test(m)) {
    if (provider === 'Ollama') return fail(`The model “${ai.ollamaModel || 'llama3.2'}” isn’t on this computer yet. In a terminal, run: ollama pull ${ai.ollamaModel || 'llama3.2'}`)
    if (provider === 'Azure') return fail('Azure couldn’t find that deployment. Check the deployment name and the endpoint address.', where)
    return fail('That model name isn’t available to your account. Clear the Model box to use the default.')
  }
  if (provider === 'ClaudeLocal' && /limit|usage/i.test(m)) return fail('Your Claude plan’s usage limit has been reached. It resets soon — or connect an API key instead.')
  return fail(`The AI service said: ${String(err.message).slice(0, 180)}`)
}

module.exports = { testAi }
