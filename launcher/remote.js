// Phone access: the same launcher UI, served over your local Wi-Fi.
//
// The model (all enforced in this file):
//   • OFF by default, every launch. It is only turned on from the desktop UI,
//     and it listens on the ONE network address chosen there (never 0.0.0.0).
//   • HTTPS only. A self-signed certificate is made the first time it is turned
//     on (and again if the address changes) and kept in Atrium's data folder,
//     its private key encrypted with safeStorage. The desktop shows the
//     certificate's SHA-256 fingerprint so you can check it on the phone before
//     accepting the browser's warning.
//   • Pairing: the desktop shows a one-time code (8 characters, valid 10
//     minutes, used once). The phone types it (or opens the link, which fills it
//     in from the URL fragment — never sent to the server in the URL) and gets a
//     random session token in an HttpOnly, Secure, SameSite=Strict cookie that
//     expires after 30 days. Only a hash of the token is stored. The desktop
//     lists paired devices and can revoke any of them.
//   • Pairing attempts are rate-limited: 5 wrong codes per address per 10
//     minutes; 20 wrong codes in total and the current code is withdrawn.
//   • Only private-network clients (10.x, 172.16–31.x, 192.168.x, 169.254.x,
//     fc00::/7, fe80::/10) are served; the Host header must be the chosen
//     address (no DNS-rebinding), and state-changing requests must come from
//     the page's own origin.
//   • The apps: each gets its own HTTPS port here (its screens' port + 1000)
//     that passes a paired phone's requests to the app on localhost. The
//     request is made to look local (Host / Origin), the pairing cookie and
//     launcher-only headers are removed, any X-Forwarded-* / Forwarded headers
//     are dropped and never added (the apps' local-mode guard refuses them),
//     and `X-Local-Session: 1` is added by the proxy itself, only on the
//     local-session call. The apps still only answer on this computer.
const https = require('https')
const http = require('http')
const net = require('net')
const os = require('os')
const fs = require('fs')
const path = require('path')
const crypto = require('crypto')

const RENDERER = path.join(__dirname, 'renderer')
const MIME = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.svg': 'image/svg+xml', '.woff2': 'font/woff2', '.png': 'image/png', '.ico': 'image/x-icon' }
const COOKIE = 'atrium_session'
const SESSION_DAYS = 30
const CODE_MINUTES = 10
const CODE_ALPHABET = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789' // no 0/O, 1/I/L
const PHONE_PORT_OFFSET = 1000

function isPrivate(addr) {
  if (!addr) return false
  let a = addr.replace(/^::ffff:/, '')
  if (a === '127.0.0.1' || a === '::1') return true
  const m = a.match(/^(\d+)\.(\d+)\.(\d+)\.(\d+)$/)
  if (m) {
    const [o1, o2] = [Number(m[1]), Number(m[2])]
    return o1 === 10 || (o1 === 172 && o2 >= 16 && o2 <= 31) || (o1 === 192 && o2 === 168) || (o1 === 169 && o2 === 254)
  }
  a = a.toLowerCase()
  return a.startsWith('fc') || a.startsWith('fd') || a.startsWith('fe8') || a.startsWith('fe9') || a.startsWith('fea') || a.startsWith('feb')
}

/** This computer's private IPv4 addresses, with the interface each belongs to. */
function lanInterfaces() {
  const out = []
  for (const [name, list] of Object.entries(os.networkInterfaces())) {
    for (const i of list || []) {
      if (i.family === 'IPv4' && !i.internal && isPrivate(i.address)) out.push({ address: i.address, name })
    }
  }
  return out
}
const lanAddresses = () => lanInterfaces().map(i => i.address)

function safeEqual(a, b) {
  const x = Buffer.from(String(a)), y = Buffer.from(String(b))
  return x.length === y.length && crypto.timingSafeEqual(x, y)
}
const sha256 = s => crypto.createHash('sha256').update(String(s)).digest('hex')

function readCookie(req, name) {
  for (const part of String(req.headers.cookie || '').split(';')) {
    const i = part.indexOf('=')
    if (i > 0 && part.slice(0, i).trim() === name) {
      try { return decodeURIComponent(part.slice(i + 1).trim()) } catch { return null }
    }
  }
  return null
}
/** The Cookie header without the launcher's own cookie (null when nothing is left). */
function withoutCookie(header, name) {
  const kept = String(header || '').split(';').map(s => s.trim()).filter(s => s && !s.startsWith(`${name}=`))
  return kept.length ? kept.join('; ') : null
}

// ── Certificate ────────────────────────────────────────────────────────────
/** A self-signed certificate for `address`, made once and reused while it is valid and names that address. */
async function ensureCertificate(store, address) {
  const cert = store.get('phone:tlsCert'), key = store.get('phone:tlsKey')
  if (cert && key) {
    try {
      const x = new crypto.X509Certificate(cert)
      const fresh = new Date(x.validTo).getTime() - Date.now() > 7 * 864e5
      if (fresh && (x.subjectAltName || '').split(/,\s*/).includes(`IP Address:${address}`)) return { cert, key, fingerprint: x.fingerprint256 }
    } catch { /* make a new one */ }
  }
  const selfsigned = require('selfsigned')
  const made = await selfsigned.generate([{ name: 'commonName', value: `Atrium phone access (${os.hostname()})` }], {
    keyType: 'ec', curve: 'P-256', algorithm: 'sha256',
    notAfterDate: new Date(Date.now() + 397 * 864e5),
    extensions: [
      { name: 'basicConstraints', cA: false },
      { name: 'keyUsage', digitalSignature: true, keyEncipherment: true, critical: true },
      { name: 'extKeyUsage', serverAuth: true },
      { name: 'subjectAltName', altNames: [{ type: 7, ip: address }] },
    ],
  })
  store.set('phone:tlsCert', made.cert)
  store.set('phone:tlsKey', made.private)
  return { cert: made.cert, key: made.private, fingerprint: new crypto.X509Certificate(made.cert).fingerprint256 }
}

// ── Paired devices ─────────────────────────────────────────────────────────
class Devices {
  constructor(file) {
    this.file = file
    this.list = []
    try { this.list = JSON.parse(fs.readFileSync(file, 'utf8')).devices || [] } catch { this.list = [] }
    this.prune()
  }
  prune() {
    const before = this.list.length
    this.list = this.list.filter(d => d && d.hash && d.expiresAt > Date.now())
    if (this.list.length !== before) this.save()
  }
  save() {
    try {
      fs.mkdirSync(path.dirname(this.file), { recursive: true })
      fs.writeFileSync(this.file, JSON.stringify({ devices: this.list }, null, 2), { mode: 0o600 })
    } catch { /* best effort */ }
  }
  add(name, userAgent) {
    const token = crypto.randomBytes(32).toString('base64url')
    const now = Date.now()
    const d = { id: crypto.randomBytes(8).toString('hex'), name, userAgent: String(userAgent || '').slice(0, 200), hash: sha256(token), createdAt: now, lastSeen: now, expiresAt: now + SESSION_DAYS * 864e5 }
    this.list.push(d)
    this.save()
    return { device: d, token }
  }
  find(token) {
    if (!token) return null
    const h = sha256(token)
    const d = this.list.find(x => safeEqual(x.hash, h))
    if (!d || d.expiresAt <= Date.now()) return null
    // Remember when it was last used, at most once a minute on disk.
    const now = Date.now()
    if (now - d.lastSeen > 60000) { d.lastSeen = now; this.save() }
    return d
  }
  revoke(id) {
    const before = this.list.length
    this.list = this.list.filter(d => d.id !== id)
    if (this.list.length !== before) this.save()
    return before !== this.list.length
  }
  view() {
    this.prune()
    return this.list.map(d => ({ id: d.id, name: d.name, createdAt: d.createdAt, lastSeen: d.lastSeen, expiresAt: d.expiresAt }))
  }
}

function deviceName(raw, ua) {
  const n = String(raw || '').replace(/[^\p{L}\p{N} ._'’()-]/gu, '').trim().slice(0, 40)
  if (n) return n
  const s = String(ua || '')
  if (/iPhone/.test(s)) return 'iPhone'
  if (/iPad/.test(s)) return 'iPad'
  if (/Android/.test(s)) return 'Android phone'
  return 'Phone'
}

// ── The launcher's own pages ───────────────────────────────────────────────
class RemoteServer {
  /**
   * @param {object} o
   * @param {{ call(method, args, opts): Promise<any>, subscribe(fn): () => void }} o.api
   * @param {() => Array<{ slug: string, phonePort: number, target: () => number }>} o.getApps
   * @param {string} o.dataDir       where devices are remembered
   * @param {{ get(name): string|null, set(name, value): void }} o.secrets  sealed store (TLS key)
   * @param {() => void} [o.onChange] paired devices or the code changed
   */
  constructor({ api, port = 5399, getApps, dataDir, secrets, onChange, listInterfaces = lanInterfaces }) {
    this.api = api
    this.listInterfaces = listInterfaces
    this.getApps = getApps
    this.port = port
    this.secrets = secrets
    this.onChange = onChange || (() => {})
    this.devices = new Devices(path.join(dataDir, 'phone-devices.json'))
    this.server = null
    this.address = null
    this.fingerprint = null
    this.code = null // { value, expiresAt }
    this.failures = new Map() // ip -> [timestamps]
    this.totalFailures = []
    this.proxies = new AppProxies({ owner: this })
    this.clients = new Set()
  }

  get origin() { return `https://${this.address}:${this.port}` }

  /** What the desktop sees. A phone gets far less (see main.js). */
  status() {
    const interfaces = this.listInterfaces()
    const on = !!this.server
    if (this.code && this.code.expiresAt <= Date.now()) this.code = null
    return {
      on,
      port: this.port,
      address: on ? this.address : null,
      interfaces,
      addresses: interfaces.map(i => i.address),
      url: on ? `${this.origin}/` : null,
      pairLink: on && this.code ? `${this.origin}/pair#${this.code.value}` : null,
      code: on && this.code ? this.code.value : null,
      codeExpiresAt: on && this.code ? this.code.expiresAt : null,
      fingerprint: on ? this.fingerprint : null,
      devices: this.devices.view(),
    }
  }

  /** A fresh one-time pairing code (the old one stops working). */
  newCode() {
    let value = ''
    for (const b of crypto.randomBytes(8)) value += CODE_ALPHABET[b % CODE_ALPHABET.length]
    this.code = { value, expiresAt: Date.now() + CODE_MINUTES * 60000 }
    this.totalFailures = []
    return this.status()
  }

  revoke(id) {
    const ok = this.devices.revoke(id)
    this.onChange()
    return ok
  }

  async start(address) {
    if (this.server) return this.status()
    const interfaces = this.listInterfaces().map(i => i.address)
    const chosen = address || interfaces[0]
    if (!chosen) throw new Error('No Wi-Fi or home network address found on this computer.')
    if (!interfaces.includes(chosen)) throw new Error('That network address isn’t on this computer any more.')
    const tls = await ensureCertificate(this.secrets, chosen)
    this.address = chosen
    this.fingerprint = tls.fingerprint
    this.tls = tls
    const server = https.createServer({ key: tls.key, cert: tls.cert, minVersion: 'TLSv1.2' }, (req, res) => this.handle(req, res).catch(err => {
      if (!res.headersSent) res.writeHead(500, { 'Content-Type': 'application/json' })
      res.end(JSON.stringify({ error: err.message }))
    }))
    server.on('tlsClientError', () => { /* a phone that hasn't accepted the certificate yet */ })
    await new Promise((resolve, reject) => {
      server.once('error', reject)
      server.listen(this.port, chosen, resolve)
    })
    this.port = server.address().port
    this.server = server
    this.unsub = this.api.subscribe(msg => {
      const data = `data: ${JSON.stringify(msg)}\n\n`
      for (const c of this.clients) c.write(data)
    })
    if (this.getApps) await this.proxies.start(this.getApps())
    this.newCode()
    return this.status()
  }

  stop() {
    this.unsub?.(); this.unsub = null
    for (const c of this.clients) c.end()
    this.clients.clear()
    this.code = null
    return new Promise(resolve => {
      if (!this.server) return resolve(this.status())
      const s = this.server
      this.proxies.stop().finally(() => s.close(() => { this.server = null; this.address = null; resolve(this.status()) }))
      s.closeAllConnections?.()
    })
  }

  /** The paired device behind this request, or null. */
  device(req) {
    return this.devices.find(readCookie(req, COOKIE))
  }

  /** Host must be exactly the address we listen on (no DNS rebinding). */
  hostOk(req, port) {
    return String(req.headers.host || '').toLowerCase() === `${this.address}:${port}`
  }

  /** Origin, when sent, must be the page's own origin. */
  originOk(req, port) {
    const o = req.headers.origin
    return !o || o === `https://${this.address}:${port}`
  }

  rateLimited(ip) {
    const now = Date.now(), window = 10 * 60000
    const mine = (this.failures.get(ip) || []).filter(t => now - t < window)
    this.failures.set(ip, mine)
    this.totalFailures = this.totalFailures.filter(t => now - t < window)
    return mine.length >= 5
  }
  noteFailure(ip) {
    const now = Date.now()
    this.failures.set(ip, [...(this.failures.get(ip) || []), now])
    this.totalFailures.push(now)
    if (this.totalFailures.length >= 20) { this.code = null; this.onChange() } // too many guesses: withdraw the code
  }

  async handle(req, res) {
    const headers = { 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff', 'Referrer-Policy': 'no-referrer', 'X-Frame-Options': 'DENY' }
    if (!isPrivate(req.socket.remoteAddress)) {
      res.writeHead(403, { ...headers, 'Content-Type': 'text/plain' })
      return res.end('Phone access only works from your own network.')
    }
    if (!this.hostOk(req, this.port)) {
      res.writeHead(421, { ...headers, 'Content-Type': 'text/plain' })
      return res.end('Wrong address.')
    }
    const url = new URL(req.url, this.origin)
    const ip = req.socket.remoteAddress

    // Pairing: the only thing an unpaired phone can do.
    if (url.pathname === '/pair' && req.method === 'POST') {
      if (!this.originOk(req, this.port) || !/^application\/json\b/i.test(req.headers['content-type'] || '')) { res.writeHead(403, headers); return res.end() }
      if (this.rateLimited(ip)) { res.writeHead(429, { ...headers, 'Content-Type': 'application/json' }); return res.end(JSON.stringify({ error: 'Too many tries. Wait a few minutes, then try again.' })) }
      let body = {}
      try { body = JSON.parse(await readBody(req, 4096)) } catch { /* below */ }
      const code = String(body.code || '').toUpperCase().replace(/[^A-Z0-9]/g, '')
      const valid = this.code && this.code.expiresAt > Date.now() && safeEqual(code, this.code.value)
      if (!valid) {
        this.noteFailure(ip)
        res.writeHead(401, { ...headers, 'Content-Type': 'application/json' })
        return res.end(JSON.stringify({ error: this.code ? 'That code isn’t right. Check it on the computer.' : 'There is no pairing code right now. Make a new one on the computer.' }))
      }
      this.code = null // one use
      const { token } = this.devices.add(deviceName(body.name, req.headers['user-agent']), req.headers['user-agent'])
      this.onChange()
      res.writeHead(200, { ...headers, 'Content-Type': 'application/json',
        'Set-Cookie': `${COOKIE}=${token}; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=${SESSION_DAYS * 86400}` })
      return res.end(JSON.stringify({ ok: true }))
    }

    const device = this.device(req)
    if (!device) {
      if (url.pathname === '/rpc' || url.pathname === '/events') { res.writeHead(401, headers); return res.end() }
      res.writeHead(url.pathname === '/' || url.pathname === '/pair' ? 200 : 401, { ...headers, 'Content-Type': 'text/html; charset=utf-8',
        'Content-Security-Policy': "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; form-action 'none'; frame-ancestors 'none'" })
      return res.end(PAIR_PAGE)
    }

    if (url.pathname === '/unpair' && req.method === 'POST') {
      if (!this.originOk(req, this.port)) { res.writeHead(403, headers); return res.end() }
      this.devices.revoke(device.id)
      this.onChange()
      res.writeHead(200, { ...headers, 'Set-Cookie': `${COOKIE}=; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=0` })
      return res.end()
    }
    if (url.pathname === '/events') {
      res.writeHead(200, { ...headers, 'Content-Type': 'text/event-stream', Connection: 'keep-alive' })
      res.write(': connected\n\n')
      this.clients.add(res)
      req.on('close', () => this.clients.delete(res))
      return
    }
    if (url.pathname === '/rpc' && req.method === 'POST') {
      // Same-origin JSON only: a page elsewhere on the network can't drive the launcher.
      if (!this.originOk(req, this.port) || !/^application\/json\b/i.test(req.headers['content-type'] || '')) {
        res.writeHead(403, headers); return res.end()
      }
      const body = await readBody(req, 256 * 1024)
      let parsed
      try { parsed = JSON.parse(body) } catch { res.writeHead(400, headers); return res.end() }
      try {
        const result = await this.api.call(String(parsed.method || ''), Array.isArray(parsed.args) ? parsed.args : [], { remote: true })
        res.writeHead(200, { ...headers, 'Content-Type': 'application/json' })
        return res.end(JSON.stringify({ result }))
      } catch (err) {
        res.writeHead(200, { ...headers, 'Content-Type': 'application/json' })
        return res.end(JSON.stringify({ error: err.message }))
      }
    }
    if (req.method !== 'GET' && req.method !== 'HEAD') { res.writeHead(405, headers); return res.end() }
    // Static renderer files.
    const rel = url.pathname === '/' ? 'index.html' : decodeURIComponent(url.pathname).replace(/^\/+/, '')
    const file = path.normalize(path.join(RENDERER, rel))
    if (!file.startsWith(RENDERER + path.sep) || !fs.existsSync(file) || !fs.statSync(file).isFile()) {
      res.writeHead(404, headers); return res.end()
    }
    res.writeHead(200, { ...headers, 'Content-Type': MIME[path.extname(file)] || 'application/octet-stream' })
    fs.createReadStream(file).pipe(res)
  }
}

const PAIR_PAGE = `<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Pair with Atrium</title>
<style>body{font-family:system-ui,sans-serif;padding:28px;max-width:420px;margin:auto;color:#1d1b19;background:#fff8f3}
h2{margin:0 0 8px}p{line-height:1.45}input{font:inherit;font-size:22px;letter-spacing:.18em;text-transform:uppercase;padding:10px 12px;width:100%;box-sizing:border-box;border:1px solid #c9bfb6;border-radius:10px}
label{display:block;margin:14px 0 6px;font-weight:600}button{margin-top:18px;font:inherit;font-weight:600;padding:12px 18px;border:0;border-radius:10px;background:#126f78;color:#fff;width:100%}
#err{color:#b3261e;min-height:1.4em}.small{font-size:13px;color:#6b625b}</style>
<h2>Pair this phone</h2>
<p>On the computer, open Atrium → Settings → Phone and type the pairing code shown there.</p>
<p class="small">Before you accept the browser's certificate warning, check that the certificate's SHA-256 fingerprint matches the one Atrium shows.</p>
<form id="f"><label for="code">Pairing code</label><input id="code" autocomplete="one-time-code" autocapitalize="characters" maxlength="12" required>
<label for="name">Name for this phone (optional)</label><input id="name" maxlength="40" style="letter-spacing:normal;text-transform:none;font-size:17px">
<div id="err" role="alert"></div><button type="submit">Pair</button></form>
<script>
var c=document.getElementById('code'),e=document.getElementById('err');
if(location.hash.length>1){c.value=location.hash.slice(1);history.replaceState(null,'',location.pathname)}
document.getElementById('f').addEventListener('submit',function(ev){ev.preventDefault();e.textContent='';
fetch('/pair',{method:'POST',credentials:'same-origin',headers:{'Content-Type':'application/json'},body:JSON.stringify({code:c.value,name:document.getElementById('name').value})})
.then(function(r){return r.json().catch(function(){return{}}).then(function(d){if(r.ok)location.replace('/');else e.textContent=d.error||('Pairing failed ('+r.status+')')})})
.catch(function(){e.textContent='Couldn\\u2019t reach Atrium.'})});
</script></html>`

function readBody(req, limit) {
  return new Promise((resolve, reject) => {
    let size = 0
    const chunks = []
    req.on('data', c => {
      size += c.length
      if (size > limit) { reject(new Error('Request too large')); req.destroy(); return }
      chunks.push(c)
    })
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')))
    req.on('error', reject)
  })
}

// ── Apps on the phone ──────────────────────────────────────────────────────
// One HTTPS listener per app on the chosen address, forwarding to the app on
// localhost: its Vite dev server (dev mode, which in turn proxies /api to the
// service) or the service itself (published build).

// Never forwarded: hop-by-hop, the launcher's own, proxy/forwarding headers
// (the apps' local-mode guard refuses any request carrying them), and fetch
// metadata that would describe the phone's origin rather than the local one.
const DROP = new Set([
  'host', 'origin', 'referer', 'cookie', 'connection', 'keep-alive', 'proxy-connection', 'proxy-authorization', 'te', 'trailer',
  'x-local-session', 'x-launcher-pair',
  'x-forwarded-for', 'x-forwarded-host', 'x-forwarded-proto', 'x-forwarded-port', 'x-forwarded-prefix', 'x-forwarded-server', 'forwarded',
  'x-real-ip', 'x-original-for', 'x-client-ip', 'cf-connecting-ip', 'true-client-ip', 'x-cluster-client-ip', 'via',
])

class AppProxies {
  constructor({ owner }) {
    this.owner = owner
    this.servers = new Map() // slug -> https.Server
  }

  async start(apps) {
    await this.stop()
    const { address, tls } = this.owner
    await Promise.all(apps.map(a => new Promise(resolve => {
      const server = https.createServer({ key: tls.key, cert: tls.cert, minVersion: 'TLSv1.2' }, (req, res) => this.forward(req, res, a))
      server.on('upgrade', (req, socket, head) => this.forwardUpgrade(req, socket, head, a))
      server.on('tlsClientError', () => {})
      server.on('error', () => resolve()) // a busy port just means that app isn't reachable from the phone
      server.listen(a.phonePort, address, () => { this.servers.set(a.slug, server); resolve() })
    })))
  }

  async stop() {
    await Promise.all([...this.servers.values()].map(s => new Promise(r => { s.close(() => r()); s.closeAllConnections?.() })))
    this.servers.clear()
  }

  /** null when allowed, else [status, message]. */
  check(req, a) {
    const o = this.owner
    if (!isPrivate(req.socket.remoteAddress)) return [403, 'Phone access only works from your own network.']
    if (!o.hostOk(req, a.phonePort)) return [421, 'Wrong address.']
    if (!o.device(req)) return [401, null]
    // A page from anywhere else (another app's port, another site) can't use this app's session.
    if (!o.originOk(req, a.phonePort)) return [403, 'Cross-origin request refused.']
    return null
  }

  localHeaders(req, a, target) {
    const out = {}
    for (const [k, v] of Object.entries(req.headers)) {
      if (DROP.has(k) || k.startsWith('sec-fetch-')) continue
      out[k] = v
    }
    out.host = `localhost:${target}`
    if (req.headers.origin) out.origin = `http://localhost:${target}`
    if (req.headers.referer) {
      try { const r = new URL(req.headers.referer); out.referer = `http://localhost:${target}${r.pathname}${r.search}` } catch { /* dropped */ }
    }
    const cookie = withoutCookie(req.headers.cookie, COOKIE)
    if (cookie) out.cookie = cookie
    // The local-session call is the one place the app needs proof it isn't a
    // cross-site form; the proxy vouches for its paired phone.
    if (req.method === 'POST' && new URL(req.url, 'http://x').pathname.replace(/\/+$/, '') === '/api/auth/local-session') out['x-local-session'] = '1'
    return out
  }

  forward(req, res, a) {
    const bad = this.check(req, a)
    if (bad) {
      res.writeHead(bad[0], { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' })
      return res.end(bad[1] ? `<!doctype html><meta name=viewport content="width=device-width"><body style="font-family:system-ui;padding:32px"><p>${bad[1]}</p></body>`
        : `<!doctype html><meta name=viewport content="width=device-width"><body style="font-family:system-ui;padding:32px"><h2>Open Atrium first</h2><p>Pair this phone in Atrium (on the computer: Settings → Phone), then open the app from Atrium on the phone.</p><p><a href="https://${this.owner.address}:${this.owner.port}/">Go to Atrium</a></p></body>`)
    }
    const target = a.target()
    const up = http.request({ host: 'localhost', port: target, method: req.method, path: req.url, headers: this.localHeaders(req, a, target), autoSelectFamily: true }, upRes => {
      const h = { ...upRes.headers }
      delete h['strict-transport-security']
      res.writeHead(upRes.statusCode || 502, h)
      upRes.pipe(res)
    })
    up.on('error', () => {
      if (!res.headersSent) res.writeHead(502, { 'Content-Type': 'text/html; charset=utf-8' })
      res.end('<!doctype html><meta name=viewport content="width=device-width"><body style="font-family:system-ui;padding:32px"><h2>This app isn’t ready yet</h2><p>Start it from Atrium, then try again.</p></body>')
    })
    req.pipe(up)
  }

  forwardUpgrade(req, socket, head, a) {
    const bad = this.check(req, a)
    if (bad) { socket.end(`HTTP/1.1 ${bad[0]} Refused\r\n\r\n`); return }
    const target = a.target()
    const up = net.connect({ host: 'localhost', port: target, autoSelectFamily: true }, () => {
      const headers = { ...this.localHeaders(req, a, target), connection: 'Upgrade' }
      const lines = [`${req.method} ${req.url} HTTP/1.1`, ...Object.entries(headers).flatMap(([k, v]) => (Array.isArray(v) ? v : [v]).map(x => `${k}: ${String(x).replace(/[\r\n]/g, '')}`))]
      up.write(lines.join('\r\n') + '\r\n\r\n')
      if (head?.length) up.write(head)
      up.pipe(socket); socket.pipe(up)
    })
    up.on('error', () => socket.destroy())
    socket.on('error', () => up.destroy())
  }
}

module.exports = { RemoteServer, AppProxies, isPrivate, lanAddresses, lanInterfaces, PHONE_PORT_OFFSET, withoutCookie, readCookie, DROP }
