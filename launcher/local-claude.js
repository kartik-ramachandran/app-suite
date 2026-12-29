// "Claude on this computer": lets every app use the Claude Code that's already
// installed and signed in here, with no API key.
//
// The apps talk to Claude through the Anthropic Messages API (each app's
// ClaudeChatClient, which reads Anthropic:BaseUrl). This module serves that
// same API on 127.0.0.1 and answers each request by running the local
// `claude -p`, so no app needs changing — the launcher just points
// Anthropic__BaseUrl at this server and hands over a per-session key.
//
// Locked down, because app requests can carry text from anywhere (a photo's
// caption, a scanned email):
//   • Listens on 127.0.0.1 only, and every request must carry this session's
//     random key (x-api-key). Nothing else on the computer or network can use it.
//   • Claude runs with NO tools (--tools ""), customisations off (--safe-mode:
//     no CLAUDE.md, hooks, MCP servers, plugins), no saved session, in an empty
//     folder. It can only read the request and write a reply.
//   • A few requests at a time; each is killed after five minutes.
//
// What's translated: system prompt, the conversation (flattened into one
// prompt — earlier turns as a transcript), images and PDFs (passed through as
// real attachments), function tools (described in the prompt; the reply's
// <tool_call> blocks become tool_use blocks), and streaming (server-sent
// events in the Messages API shape).
const http = require('http')
const { spawn, execFile } = require('child_process')
const { randomBytes, randomUUID, timingSafeEqual } = require('crypto')
const fs = require('fs')
/** Constant-time comparison of a presented key with ours. */
const sameSecret = (presented, expected) => {
  const a = Buffer.from(String(presented || '')), b = Buffer.from(String(expected || ''))
  return a.length === b.length && b.length > 0 && timingSafeEqual(a, b)
}
const os = require('os')
const path = require('path')

const isWin = process.platform === 'win32'

/** Where `claude` lives, or null. Uses the same PATH a terminal would. */
function findClaude() {
  return new Promise(resolve => {
    execFile(isWin ? 'where' : 'which', ['claude'], { windowsHide: true }, (err, out) => {
      if (err) return resolve(null)
      const first = String(out).split(/\r?\n/).map(s => s.trim()).filter(Boolean)
      // Prefer the .exe / .cmd shim on Windows; a bare extensionless file can't be spawned directly.
      const pick = isWin ? (first.find(p => /\.(exe|cmd)$/i.test(p)) || first[0]) : first[0]
      resolve(pick && fs.existsSync(pick) ? pick : null)
    })
  })
}

const MAX_PARALLEL = 4
const TIMEOUT_MS = 5 * 60 * 1000
const MAX_BODY = 60 * 1024 * 1024 // photos and PDFs arrive base64-encoded

class LocalClaude {
  /** @param {{ findBin: () => Promise<string|null>, workDir: string }} o */
  constructor({ findBin, workDir }) {
    this.findBin = findBin
    this.workDir = workDir
    this.key = `local-${randomBytes(24).toString('hex')}`
    this.server = null
    this.port = null
    this.running = 0
    this.waiting = []
    this.children = new Set()
    this.state = { installed: false, signedIn: false, version: null, checked: false }
  }

  get url() { return this.port ? `http://127.0.0.1:${this.port}` : null }
  get ready() { return this.state.installed && this.state.signedIn && !!this.server }

  /** Is Claude Code installed here, and signed in? */
  async detect() {
    const bin = await this.findBin()
    if (!bin) { this.state = { installed: false, signedIn: false, version: null, checked: true }; return this.state }
    const run = args => new Promise(resolve => execFile(bin, args, { windowsHide: true, timeout: 20000, shell: isWin && /\.cmd$/i.test(bin) },
      (err, out) => resolve(err ? null : String(out))))
    const [version, auth] = await Promise.all([run(['--version']), run(['auth', 'status', '--json'])])
    let signedIn = false
    try { signedIn = JSON.parse(auth || '{}').loggedIn === true } catch { /* older CLI: assume yes if it answered */ signedIn = !!auth }
    this.bin = bin
    this.state = { installed: true, signedIn, version: version ? version.trim().split(/\s/)[0] : null, checked: true }
    return this.state
  }

  async start() {
    if (this.server) return
    fs.mkdirSync(this.workDir, { recursive: true })
    this.server = http.createServer((req, res) => this.handle(req, res).catch(err => this.fail(res, 500, err.message)))
    await new Promise((resolve, reject) => {
      this.server.once('error', reject)
      this.server.listen(0, '127.0.0.1', () => { this.port = this.server.address().port; resolve() })
    })
  }

  stop() {
    for (const c of this.children) killTree(c)
    this.server?.close()
    this.server = null
    this.port = null
  }

  fail(res, status, message, type = 'api_error') {
    if (res.headersSent) { try { res.end() } catch { /* gone */ } return }
    res.writeHead(status, { 'content-type': 'application/json' })
    res.end(JSON.stringify({ type: 'error', error: { type, message } }))
  }

  async handle(req, res) {
    const url = new URL(req.url, 'http://127.0.0.1')
    if (req.method !== 'POST' || url.pathname !== '/v1/messages') return this.fail(res, 404, 'Not found', 'not_found_error')
    if (!sameSecret(req.headers['x-api-key'], this.key)) return this.fail(res, 401, 'Invalid key', 'authentication_error')
    if (!this.state.signedIn) return this.fail(res, 401, 'Claude on this computer isn’t signed in. Open Claude Code once and sign in.', 'authentication_error')

    const chunks = []; let size = 0
    for await (const c of req) { size += c.length; if (size > MAX_BODY) return this.fail(res, 413, 'Request too large', 'request_too_large'); chunks.push(c) }
    let body
    try { body = JSON.parse(Buffer.concat(chunks).toString('utf8')) } catch { return this.fail(res, 400, 'Body is not JSON', 'invalid_request_error') }
    if (!Array.isArray(body.messages) || !body.messages.length) return this.fail(res, 400, 'messages is required', 'invalid_request_error')

    await this.slot()
    try { await this.answer(body, req, res) } finally { this.release() }
  }

  slot() {
    if (this.running < MAX_PARALLEL) { this.running++; return Promise.resolve() }
    return new Promise(resolve => this.waiting.push(resolve))
  }
  release() {
    const next = this.waiting.shift()
    if (next) next(); else this.running--
  }

  /** Run `claude -p` for one Messages request and reply in the API's shape. */
  async answer(body, req, res) {
    const tools = Array.isArray(body.tools) && body.tools.length && body.tool_choice?.type !== 'none' ? body.tools : null
    const system = [flattenSystem(body.system), tools ? toolProtocol(tools, body.tool_choice) : ''].filter(Boolean).join('\n\n')
    const content = buildPrompt(body.messages, !!tools)
    const model = typeof body.model === 'string' && /^claude-[a-z0-9.-]{2,60}$/i.test(body.model) ? body.model : null
    const streamOut = body.stream === true

    const id = `msg_local_${randomUUID().replace(/-/g, '')}`
    const sysFile = path.join(this.workDir, `${id}.system.txt`)
    fs.writeFileSync(sysFile, system || 'You are a helpful assistant.')
    const args = ['-p', '--input-format', 'stream-json', '--output-format', 'stream-json', '--verbose',
      '--safe-mode', '--tools', '', '--strict-mcp-config', '--no-session-persistence',
      '--system-prompt-file', sysFile]
    // Live text only when there are no tools (a tool call must be parsed whole).
    const live = streamOut && !tools
    if (live) args.push('--include-partial-messages')
    if (model) args.push('--model', model)

    const child = spawn(this.bin, args, { cwd: this.workDir, windowsHide: true, shell: isWin && /\.cmd$/i.test(this.bin) })
    this.children.add(child)
    const timer = setTimeout(() => killTree(child), TIMEOUT_MS)
    // The app gave up (closed the request): stop Claude too.
    res.on('close', () => { if (child.exitCode === null) killTree(child) })

    const sse = (event, data) => res.write(`event: ${event}\ndata: ${JSON.stringify({ type: event, ...data })}\n\n`)
    let started = false
    const startStream = () => {
      if (started) return
      started = true
      res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-cache', connection: 'keep-alive' })
      sse('message_start', { message: { id, type: 'message', role: 'assistant', model: model || 'claude', content: [], stop_reason: null, stop_sequence: null, usage: { input_tokens: 0, output_tokens: 0 } } })
      if (live) sse('content_block_start', { index: 0, content_block: { type: 'text', text: '' } })
    }

    let buf = '', result = null, stderr = ''
    child.stdout.on('data', d => {
      buf += d
      let nl
      while ((nl = buf.indexOf('\n')) >= 0) {
        const line = buf.slice(0, nl).trim(); buf = buf.slice(nl + 1)
        if (!line) continue
        let ev; try { ev = JSON.parse(line) } catch { continue }
        if (ev.type === 'result') result = ev
        if (live && ev.type === 'stream_event' && ev.event?.type === 'content_block_delta' && ev.event.delta?.type === 'text_delta') {
          startStream()
          sse('content_block_delta', { index: 0, delta: { type: 'text_delta', text: ev.event.delta.text } })
        }
      }
    })
    child.stderr.on('data', d => { stderr = (stderr + d).slice(-4000) })
    child.stdin.on('error', () => { /* exited early; reported below */ })
    child.stdin.end(JSON.stringify({ type: 'user', message: { role: 'user', content } }) + '\n')

    const code = await new Promise(resolve => { child.on('exit', resolve); child.on('error', () => resolve(-1)) })
    clearTimeout(timer)
    this.children.delete(child)
    fs.rm(sysFile, { force: true }, () => {})

    if (!result || result.is_error) {
      const message = (result?.result || stderr.trim().split(/\r?\n/).pop() || `Claude exited (${code})`).slice(0, 500)
      const overloaded = /rate limit|overloaded|usage limit|limit reached/i.test(message)
      if (started) { sse('error', { error: { type: overloaded ? 'overloaded_error' : 'api_error', message } }); return res.end() }
      return this.fail(res, overloaded ? 529 : 500, message, overloaded ? 'overloaded_error' : 'api_error')
    }

    const text = String(result.result || '')
    const blocks = tools ? splitToolCalls(text, tools) : [{ type: 'text', text }]
    const stopReason = blocks.some(b => b.type === 'tool_use') ? 'tool_use' : 'end_turn'
    const usage = { input_tokens: result.usage?.input_tokens || 0, output_tokens: result.usage?.output_tokens || 0 }

    if (!streamOut) {
      res.writeHead(200, { 'content-type': 'application/json' })
      return res.end(JSON.stringify({ id, type: 'message', role: 'assistant', model: model || 'claude', content: blocks, stop_reason: stopReason, stop_sequence: null, usage }))
    }
    startStream()
    if (live) sse('content_block_stop', { index: 0 })
    else blocks.forEach((b, index) => {
      if (b.type === 'text') {
        sse('content_block_start', { index, content_block: { type: 'text', text: '' } })
        sse('content_block_delta', { index, delta: { type: 'text_delta', text: b.text } })
      } else {
        sse('content_block_start', { index, content_block: { type: 'tool_use', id: b.id, name: b.name, input: {} } })
        sse('content_block_delta', { index, delta: { type: 'input_json_delta', partial_json: JSON.stringify(b.input) } })
      }
      sse('content_block_stop', { index })
    })
    sse('message_delta', { delta: { stop_reason: stopReason, stop_sequence: null }, usage })
    sse('message_stop', {})
    res.end()
  }
}

// ── Translation ─────────────────────────────────────────────────────────────

function flattenSystem(system) {
  if (!system) return ''
  if (typeof system === 'string') return system
  if (Array.isArray(system)) return system.map(b => (typeof b === 'string' ? b : b?.text || '')).join('\n')
  return ''
}

const asBlocks = content => (typeof content === 'string' ? [{ type: 'text', text: content }] : Array.isArray(content) ? content : [])

/**
 * One user message for the CLI. A single-turn request passes straight
 * through; a longer conversation becomes a transcript followed by the latest
 * user turn. Images and PDFs keep their place as real attachments.
 */
function buildPrompt(messages, withTools) {
  const out = []
  const attach = b => {
    if ((b.type === 'image' || b.type === 'document') && b.source?.type === 'base64') out.push({ type: b.type, source: b.source })
    else if (b.type === 'image' && b.source?.type === 'url') out.push({ type: 'text', text: `[Image: ${b.source.url}]` })
  }
  const textOf = (role, b) => {
    if (b.type === 'text') return b.text || ''
    if (b.type === 'tool_use') return `<tool_call>${JSON.stringify({ name: b.name, input: b.input || {} })}</tool_call>`
    if (b.type === 'tool_result') {
      const r = typeof b.content === 'string' ? b.content : asBlocks(b.content).map(x => x.text || '').join('\n')
      return `[Result of the tool call: ${r}]`
    }
    return ''
  }
  if (messages.length === 1 && messages[0].role === 'user') {
    for (const b of asBlocks(messages[0].content)) {
      if (b.type === 'text') out.push({ type: 'text', text: b.text || '' })
      else if (b.type === 'tool_result') out.push({ type: 'text', text: textOf('user', b) })
      else attach(b)
    }
    if (!out.some(b => b.type === 'text')) out.push({ type: 'text', text: 'Please respond.' })
    return out
  }
  out.push({ type: 'text', text: 'Here is the conversation so far. Reply as the assistant to the last message.\n' })
  messages.forEach(m => {
    const label = m.role === 'assistant' ? 'Assistant' : 'User'
    const texts = []
    for (const b of asBlocks(m.content)) {
      if (b.type === 'image' || b.type === 'document') { if (texts.length) { out.push({ type: 'text', text: `${label}: ${texts.join('\n')}` }); texts.length = 0 } attach(b) }
      else { const t = textOf(m.role, b); if (t) texts.push(t) }
    }
    if (texts.length) out.push({ type: 'text', text: `${label}: ${texts.join('\n')}` })
  })
  if (withTools) out.push({ type: 'text', text: '\n(Reply now — either a final answer, or tool calls as described.)' })
  return out
}

function toolProtocol(tools, choice) {
  const list = tools.map(t => `- ${t.name}: ${t.description || ''}\n  input JSON Schema: ${JSON.stringify(t.input_schema || { type: 'object' })}`).join('\n')
  const must = choice?.type === 'any' ? 'You MUST call at least one tool in this reply.'
    : choice?.type === 'tool' ? `You MUST call the tool "${choice.name}" in this reply.` : 'Call a tool only when it helps.'
  return `You can call these tools:\n${list}\n\nTo call a tool, write exactly <tool_call>{"name": "TOOL_NAME", "input": {...}}</tool_call> — the JSON on one line, matching the tool's schema — and then stop; the results will come back to you. You may call several tools in one reply. ${must} When you have everything you need, reply normally without any <tool_call>.`
}

function splitToolCalls(text, tools) {
  const names = new Set(tools.map(t => t.name))
  const blocks = []
  const re = /<tool_call>\s*([\s\S]*?)\s*<\/tool_call>/g
  let last = 0, m
  while ((m = re.exec(text))) {
    let call = null
    try { call = JSON.parse(m[1]) } catch { /* not valid: leave as text */ }
    if (!call || !names.has(call.name)) continue
    const before = text.slice(last, m.index).trim()
    if (before) blocks.push({ type: 'text', text: before })
    blocks.push({ type: 'tool_use', id: `toolu_local_${randomUUID().replace(/-/g, '').slice(0, 20)}`, name: call.name, input: call.input && typeof call.input === 'object' ? call.input : {} })
    last = re.lastIndex
  }
  const rest = text.slice(last).trim()
  // After a tool call, the model was told to stop; anything after it is noise.
  if (rest && !blocks.some(b => b.type === 'tool_use')) blocks.push({ type: 'text', text: rest })
  if (!blocks.length) blocks.push({ type: 'text', text })
  return blocks
}

function killTree(child) {
  if (!child?.pid || child.exitCode !== null) return
  if (isWin) execFile('taskkill', ['/PID', String(child.pid), '/T', '/F'], { windowsHide: true }, () => {})
  else { try { child.kill('SIGTERM') } catch { /* gone */ } }
}

module.exports = { LocalClaude, findClaude }
