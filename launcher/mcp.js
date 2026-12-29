// MCP integrations: servers set up once in Atrium (Settings → Integrations),
// usable by every app.
//
// • Each server is either a program on this computer (stdio: command, args,
//   environment) or a web address (Streamable HTTP, falling back to SSE, with
//   optional headers such as Authorization).
// • Atrium connects to them and runs ONE gateway: an MCP server on 127.0.0.1.
//   Each app gets its own token (passed as AtriumMcp__Url / AtriumMcp__Token),
//   and through it sees only the tools of the servers that app may use, named
//   "<server>__<tool>". So an app speaks MCP to one place, and Atrium keeps the
//   connections, secrets and permissions.
// • Secrets (environment values, header values) stay in Atrium's settings on
//   this computer; the window only ever sees that they're set.
const http = require('http')
const { randomBytes, timingSafeEqual } = require('crypto')
/** Constant-time comparison of a presented secret with the expected one. */
const sameSecret = (presented, expected) => {
  const a = Buffer.from(String(presented || '')), b = Buffer.from(String(expected || ''))
  return a.length === b.length && b.length > 0 && timingSafeEqual(a, b)
}
const { Client } = require('@modelcontextprotocol/sdk/client/index.js')
const { StdioClientTransport } = require('@modelcontextprotocol/sdk/client/stdio.js')
const { StreamableHTTPClientTransport } = require('@modelcontextprotocol/sdk/client/streamableHttp.js')
const { SSEClientTransport } = require('@modelcontextprotocol/sdk/client/sse.js')
const { Server } = require('@modelcontextprotocol/sdk/server/index.js')
const { StreamableHTTPServerTransport } = require('@modelcontextprotocol/sdk/server/streamableHttp.js')
const { ListToolsRequestSchema, CallToolRequestSchema } = require('@modelcontextprotocol/sdk/types.js')

const CLIENT_INFO = { name: 'atrium', version: '1.0.0' }
const CONNECT_TIMEOUT_MS = 20000

/** "My Files!" -> "my_files": the prefix that keeps tool names apart. */
const keyOf = name => String(name || 'server').toLowerCase().replace(/[^a-z0-9]+/g, '_').replace(/^_|_$/g, '').slice(0, 24) || 'server'

/** Splits "a b 'c d'" into ["a", "b", "c d"]. */
function splitArgs(line) {
  const out = []
  const re = /"([^"]*)"|'([^']*)'|(\S+)/g
  let m
  while ((m = re.exec(String(line || '')))) out.push(m[1] ?? m[2] ?? m[3])
  return out
}

/** Parses "KEY=value" (env) or "Name: value" (headers) lines into an object. */
function parsePairs(text, sep) {
  const out = {}
  for (const raw of String(text || '').split(/\r?\n/)) {
    const line = raw.trim()
    if (!line || line.startsWith('#')) continue
    const i = line.indexOf(sep)
    if (i <= 0) continue
    out[line.slice(0, i).trim()] = line.slice(i + 1).trim()
  }
  return out
}

function withTimeout(promise, ms, what) {
  let t
  return Promise.race([promise, new Promise((_, reject) => { t = setTimeout(() => reject(new Error(`${what} took too long.`)), ms) })])
    .finally(() => clearTimeout(t))
}

class McpHub {
  /** @param {{ getServers: () => object[] }} o  enabled server configs from settings */
  constructor({ getServers }) {
    this.getServers = getServers
    this.clients = new Map() // id -> { sig, client, tools }
    this.status = new Map()  // id -> { state: 'connected' | 'error', tools, error }
    this.tokens = new Map()  // token -> app slug
    this.gateway = null
    this.port = null
  }

  // ── Connections to the servers ──────────────────────────────────────────
  async connect(cfg) {
    const sig = JSON.stringify([cfg.type, cfg.command, cfg.args, cfg.env, cfg.url, cfg.headers])
    const have = this.clients.get(cfg.id)
    if (have && have.sig === sig) return have
    if (have) await have.client.close().catch(() => {})
    const client = new Client(CLIENT_INFO, { capabilities: {} })
    try {
      if (cfg.type === 'command') {
        if (!cfg.command) throw new Error('Add the program to run.')
        await withTimeout(client.connect(new StdioClientTransport({
          command: cfg.command, args: splitArgs(cfg.args),
          env: { ...process.env, ...parsePairs(cfg.env, '=') }, stderr: 'ignore',
        })), CONNECT_TIMEOUT_MS, 'Starting it')
      } else {
        const url = new URL(cfg.url)
        if (!/^https?:$/.test(url.protocol)) throw new Error('The address must start with http:// or https://.')
        const requestInit = { headers: parsePairs(cfg.headers, ':') }
        try {
          await withTimeout(client.connect(new StreamableHTTPClientTransport(url, { requestInit })), CONNECT_TIMEOUT_MS, 'Connecting')
        } catch {
          // Older servers speak SSE.
          await withTimeout(client.connect(new SSEClientTransport(url, { requestInit })), CONNECT_TIMEOUT_MS, 'Connecting')
        }
      }
      const { tools } = await withTimeout(client.listTools(), CONNECT_TIMEOUT_MS, 'Listing its tools')
      const entry = { sig, client, tools }
      this.clients.set(cfg.id, entry)
      this.status.set(cfg.id, { state: 'connected', tools: tools.length, error: null })
      return entry
    } catch (err) {
      await client.close().catch(() => {})
      this.clients.delete(cfg.id)
      this.status.set(cfg.id, { state: 'error', tools: 0, error: plain(err) })
      throw new Error(plain(err))
    }
  }

  /** For Settings → Test: connect and list the tools. */
  async test(cfg) {
    try {
      const { tools } = await this.connect(cfg)
      return { ok: true, tools: tools.map(t => ({ name: t.name, description: (t.description || '').split('\n')[0].slice(0, 160) })) }
    } catch (err) { return { ok: false, error: err.message } }
  }

  /** Drop connections to servers that were removed, turned off or changed. */
  async sync() {
    const live = new Map(this.getServers().map(s => [s.id, s]))
    for (const [id, c] of this.clients) {
      if (!live.has(id)) { await c.client.close().catch(() => {}); this.clients.delete(id); this.status.delete(id) }
    }
  }

  statusOf(id) { return this.status.get(id) || null }

  // ── The gateway the apps talk to ────────────────────────────────────────
  serversFor(slug) {
    return this.getServers().filter(s => s.enabled && (s.apps === 'all' || (Array.isArray(s.apps) && s.apps.includes(slug))))
  }

  tokenFor(slug) {
    for (const [t, s] of this.tokens) if (s === slug) return t
    const token = randomBytes(24).toString('hex')
    this.tokens.set(token, slug)
    return token
  }

  get url() { return this.port ? `http://127.0.0.1:${this.port}/mcp` : null }

  /** Environment for one app: where the gateway is and its own token. */
  envFor(slug) {
    return this.url ? { AtriumMcp__Url: this.url, AtriumMcp__Token: this.tokenFor(slug) } : {}
  }

  async startGateway() {
    if (this.gateway) return
    this.gateway = http.createServer((req, res) => this.handle(req, res).catch(err => {
      if (!res.headersSent) res.writeHead(500, { 'Content-Type': 'application/json' })
      res.end(JSON.stringify({ jsonrpc: '2.0', error: { code: -32603, message: plain(err) }, id: null }))
    }))
    await new Promise((resolve, reject) => {
      this.gateway.once('error', reject)
      this.gateway.listen(0, '127.0.0.1', () => { this.port = this.gateway.address().port; resolve() })
    })
  }

  async handle(req, res) {
    const url = new URL(req.url, 'http://127.0.0.1')
    if (url.pathname !== '/mcp') { res.writeHead(404); return res.end() }
    const auth = String(req.headers.authorization || '')
    const slug = this.tokens.get(auth.startsWith('Bearer ') ? auth.slice(7) : '')
    if (!slug) { res.writeHead(401, { 'Content-Type': 'application/json' }); return res.end(JSON.stringify({ error: 'Invalid token' })) }
    // Stateless: one MCP server per request, scoped to this app.
    if (req.method !== 'POST') { res.writeHead(405, { Allow: 'POST' }); return res.end() }
    const body = await readJson(req)
    const server = new Server({ name: 'atrium-gateway', version: '1.0.0' }, { capabilities: { tools: {} } })
    server.setRequestHandler(ListToolsRequestSchema, async () => ({ tools: (await this.toolsFor(slug)).map(t => t.exposed) }))
    server.setRequestHandler(CallToolRequestSchema, async request => {
      const hit = (await this.toolsFor(slug)).find(t => t.exposed.name === request.params.name)
      if (!hit) return { isError: true, content: [{ type: 'text', text: `No tool called ${request.params.name} is available to this app.` }] }
      return hit.client.callTool({ name: hit.tool.name, arguments: request.params.arguments || {} })
    })
    const transport = new StreamableHTTPServerTransport({ sessionIdGenerator: undefined, enableJsonResponse: true })
    res.on('close', () => { transport.close().catch(() => {}); server.close().catch(() => {}) })
    await server.connect(transport)
    await transport.handleRequest(req, res, body)
  }

  /** The tools an app may use, across its allowed servers, prefixed by server. */
  async toolsFor(slug) {
    const out = []
    for (const cfg of this.serversFor(slug)) {
      let entry
      try { entry = await this.connect(cfg) } catch { continue } // an unreachable server just contributes nothing
      for (const tool of entry.tools) {
        out.push({ client: entry.client, tool, exposed: { ...tool, name: `${keyOf(cfg.name)}__${tool.name}`.slice(0, 64), description: `[${cfg.name}] ${tool.description || ''}`.trim() } })
      }
    }
    return out
  }

  /** Connects to the gateway exactly as an app does (its URL and token) and lists what it sees. */
  async checkAs(slug) {
    const client = new Client({ name: `check-${slug}`, version: '1.0.0' }, { capabilities: {} })
    try {
      await withTimeout(client.connect(new StreamableHTTPClientTransport(new URL(this.url), {
        requestInit: { headers: { Authorization: `Bearer ${this.tokenFor(slug)}` } },
      })), CONNECT_TIMEOUT_MS, 'Connecting to the gateway')
      const { tools } = await client.listTools()
      return { ok: true, tools: tools.map(t => t.name) }
    } catch (err) { return { ok: false, error: plain(err) } }
    finally { await client.close().catch(() => {}) }
  }

  async close() {
    for (const c of this.clients.values()) await c.client.close().catch(() => {})
    this.clients.clear()
    await new Promise(r => (this.gateway ? this.gateway.close(() => r()) : r()))
    this.gateway = null
    this.port = null
  }
}

function readJson(req) {
  return new Promise((resolve, reject) => {
    const chunks = []; let size = 0
    req.on('data', c => { size += c.length; if (size > 4 * 1024 * 1024) { reject(new Error('Too large')); req.destroy() } else chunks.push(c) })
    req.on('end', () => { try { resolve(chunks.length ? JSON.parse(Buffer.concat(chunks).toString('utf8')) : undefined) } catch (e) { reject(e) } })
    req.on('error', reject)
  })
}

/** Errors in everyday words. */
function plain(err) {
  const m = String(err?.message || err)
  if (/ENOENT|not recognized|cannot find/i.test(m)) return 'That program isn’t installed on this computer, or the name is wrong.'
  if (/ECONNREFUSED|ENOTFOUND|EAI_AGAIN|fetch failed/i.test(m)) return 'Couldn’t reach that address. Check it, and that the server is running.'
  if (/401|403|unauthori[sz]ed|forbidden/i.test(m)) return 'The server said no — the key or token is missing or wrong.'
  if (/took too long/i.test(m)) return m
  return m.slice(0, 240)
}

// ── Atrium as an MCP server ────────────────────────────────────────────────
// So other AI tools (Claude Code, Claude Desktop, Cursor, agents) can use what
// Atrium has: its own tools (list, open, start, restart apps), PDF Services'
// tools on the saved-files folder, and — if allowed — the servers connected in
// Integrations. Loopback only, and every request needs the key from Settings.
class ExposedServer {
  /**
   * @param {object} o
   * @param {McpHub} o.hub
   * @param {() => { enabled: boolean, key: string, shareConnected: boolean }} o.getConfig
   * @param {object[]} o.ownTools   [{ name, description, inputSchema, run(args) -> string }]
   * @param {() => object|null} o.getPdfServer  PDF Services' own MCP (url + headers), when it's running
   */
  constructor({ hub, getConfig, ownTools, getPdfServer, port = 5398 }) {
    Object.assign(this, { hub, getConfig, ownTools, getPdfServer, port })
    this.server = null
  }

  get url() { return `http://127.0.0.1:${this.port}/mcp` }
  get running() { return !!this.server }

  async start() {
    if (this.server) return
    this.server = http.createServer((req, res) => this.handle(req, res).catch(err => {
      if (!res.headersSent) res.writeHead(500, { 'Content-Type': 'application/json' })
      res.end(JSON.stringify({ jsonrpc: '2.0', error: { code: -32603, message: plain(err) }, id: null }))
    }))
    await new Promise((resolve, reject) => {
      this.server.once('error', err => { this.server = null; reject(err.code === 'EADDRINUSE' ? new Error(`Port ${this.port} is already in use by another program.`) : err) })
      this.server.listen(this.port, '127.0.0.1', resolve)
    })
  }

  async stop() {
    if (!this.server) return
    await new Promise(r => { this.server.close(() => r()); this.server.closeAllConnections?.() })
    this.server = null
  }

  async tools() {
    const out = this.ownTools.map(t => ({ exposed: { name: t.name, description: t.description, inputSchema: t.inputSchema }, run: t.run }))
    const pdf = this.getPdfServer()
    if (pdf) {
      try {
        const entry = await this.hub.connect(pdf)
        for (const tool of entry.tools) out.push({ exposed: { ...tool, description: `[PDF Services — files in your saved-files folder] ${tool.description || ''}` }, client: entry.client, tool })
      } catch { /* PDF Services not answering: its tools just aren't listed */ }
    }
    if (this.getConfig().shareConnected) {
      for (const cfg of this.hub.getServers().filter(s => s.enabled)) {
        try {
          const entry = await this.hub.connect(cfg)
          for (const tool of entry.tools) out.push({ exposed: { ...tool, name: `${keyOf(cfg.name)}__${tool.name}`.slice(0, 64), description: `[${cfg.name}] ${tool.description || ''}`.trim() }, client: entry.client, tool })
        } catch { /* skip */ }
      }
    }
    return out
  }

  async handle(req, res) {
    const cfg = this.getConfig()
    const url = new URL(req.url, 'http://127.0.0.1')
    if (url.pathname !== '/mcp') { res.writeHead(404); return res.end() }
    const auth = String(req.headers.authorization || '')
    if (!cfg.enabled || !cfg.key || !sameSecret(auth, `Bearer ${cfg.key}`)) {
      res.writeHead(401, { 'Content-Type': 'application/json' })
      return res.end(JSON.stringify({ error: 'Atrium needs the key shown in Settings → Integrations.' }))
    }
    if (req.method !== 'POST') { res.writeHead(405, { Allow: 'POST' }); return res.end() }
    const body = await readJson(req)
    const server = new Server({ name: 'atrium', version: '1.0.0' }, { capabilities: { tools: {} } })
    server.setRequestHandler(ListToolsRequestSchema, async () => ({ tools: (await this.tools()).map(t => t.exposed) }))
    server.setRequestHandler(CallToolRequestSchema, async request => {
      const hit = (await this.tools()).find(t => t.exposed.name === request.params.name)
      if (!hit) return { isError: true, content: [{ type: 'text', text: `Atrium has no tool called ${request.params.name}.` }] }
      if (hit.run) {
        try { return { content: [{ type: 'text', text: String(await hit.run(request.params.arguments || {})) }] } }
        catch (err) { return { isError: true, content: [{ type: 'text', text: plain(err) }] } }
      }
      return hit.client.callTool({ name: hit.tool.name, arguments: request.params.arguments || {} })
    })
    const transport = new StreamableHTTPServerTransport({ sessionIdGenerator: undefined, enableJsonResponse: true })
    res.on('close', () => { transport.close().catch(() => {}); server.close().catch(() => {}) })
    await server.connect(transport)
    await transport.handleRequest(req, res, body)
  }
}

module.exports = { McpHub, ExposedServer, keyOf, splitArgs, parsePairs }
