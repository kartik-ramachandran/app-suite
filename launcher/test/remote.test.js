// Phone access: pairing, cookies, rate limits and what the app proxy forwards.
// Runs in plain node (no Electron): `npm test`.
const test = require('node:test')
const assert = require('node:assert')
const http = require('http')
const https = require('https')
const net = require('net')
const os = require('os')
const fs = require('fs')
const path = require('path')
const { RemoteServer } = require('../remote')

const freePort = () => new Promise(resolve => { const s = net.createServer().listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => resolve(p)) }) })

function request(port, { method = 'GET', path: p = '/', headers = {}, body } = {}) {
  return new Promise((resolve, reject) => {
    const req = https.request({ host: '127.0.0.1', port, method, path: p, headers: { host: `127.0.0.1:${port}`, ...headers }, rejectUnauthorized: false }, res => {
      const fingerprint = res.socket?.getPeerCertificate?.()?.fingerprint256
      let data = ''
      res.on('data', d => { data += d })
      res.on('end', () => resolve({ status: res.statusCode, headers: res.headers, body: data, fingerprint }))
    })
    req.on('error', reject)
    if (body) req.write(body)
    req.end()
  })
}

test('phone access: pairing, session cookie, proxy header hygiene', async t => {
  // A stand-in for an app: echoes what it received.
  let seen = null
  const upstream = http.createServer((req, res) => { seen = { method: req.method, url: req.url, headers: req.headers }; res.end('{}') })
  await new Promise(r => upstream.listen(0, 'localhost', r))
  const targetPort = upstream.address().port
  const phonePort = await freePort()

  const store = new Map()
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'atrium-remote-'))
  const remote = new RemoteServer({
    api: { call: async (m, args, o) => ({ m, remote: o.remote }), subscribe: () => () => {} },
    port: 0,
    getApps: () => [{ slug: 'demo', phonePort, target: () => targetPort }],
    dataDir,
    secrets: { get: k => store.get(k) || null, set: (k, v) => store.set(k, v) },
    listInterfaces: () => [{ address: '127.0.0.1', name: 'test' }],
  })
  t.after(async () => { await remote.stop(); upstream.close(); fs.rmSync(dataDir, { recursive: true, force: true }) })

  const st = await remote.start('127.0.0.1')
  assert.equal(st.on, true)
  assert.match(st.code, /^[A-Z2-9]{8}$/)
  assert.ok(st.fingerprint)
  const port = remote.port
  const origin = `https://127.0.0.1:${port}`

  // Unpaired: the pairing page, and the API refuses.
  const page = await request(port)
  assert.equal(page.status, 200)
  assert.match(page.body, /Pair this phone/)
  assert.equal(page.fingerprint, st.fingerprint)
  assert.equal((await request(port, { method: 'POST', path: '/rpc', headers: { 'content-type': 'application/json', origin }, body: '{"method":"apps"}' })).status, 401)
  // Wrong Host (DNS rebinding) is refused outright.
  assert.equal((await request(port, { headers: { host: `evil.example:${port}` } })).status, 421)
  // Cross-origin pairing attempt refused.
  assert.equal((await request(port, { method: 'POST', path: '/pair', headers: { 'content-type': 'application/json', origin: 'https://evil.example' }, body: JSON.stringify({ code: st.code }) })).status, 403)

  // Pair with the code.
  const paired = await request(port, { method: 'POST', path: '/pair', headers: { 'content-type': 'application/json', origin }, body: JSON.stringify({ code: st.code.toLowerCase(), name: 'Test phone' }) })
  assert.equal(paired.status, 200)
  const setCookie = String(paired.headers['set-cookie'])
  assert.match(setCookie, /^atrium_session=[A-Za-z0-9_-]{40,};/)
  for (const flag of ['HttpOnly', 'Secure', 'SameSite=Strict', 'Max-Age=']) assert.ok(setCookie.includes(flag), flag)
  const cookie = setCookie.split(';')[0]
  assert.equal(remote.status().devices.length, 1)
  assert.equal(remote.status().devices[0].name, 'Test phone')
  assert.equal(remote.status().code, null, 'the code is used up')

  // Paired: the API answers, marked remote.
  const rpc = await request(port, { method: 'POST', path: '/rpc', headers: { 'content-type': 'application/json', origin, cookie }, body: '{"method":"apps"}' })
  assert.equal(rpc.status, 200)
  assert.deepEqual(JSON.parse(rpc.body).result, { m: 'apps', remote: true })
  // …but not from another origin, nor as a non-JSON (form) post.
  assert.equal((await request(port, { method: 'POST', path: '/rpc', headers: { 'content-type': 'application/json', origin: 'https://evil.example', cookie }, body: '{}' })).status, 403)
  assert.equal((await request(port, { method: 'POST', path: '/rpc', headers: { 'content-type': 'text/plain', origin, cookie }, body: '{}' })).status, 403)

  // The app proxy: what reaches the app.
  const phoneOrigin = `https://127.0.0.1:${phonePort}`
  const proxied = await request(phonePort, { method: 'POST', path: '/api/things?x=1', headers: {
    origin: phoneOrigin, referer: `${phoneOrigin}/page?q=2`, cookie: `${cookie}; other=1`,
    'x-forwarded-for': '1.2.3.4', 'x-forwarded-host': 'evil', forwarded: 'for=1.2.3.4', 'x-real-ip': '1.2.3.4',
    'sec-fetch-site': 'cross-site', 'x-local-session': '1', 'content-type': 'application/json',
  }, body: '{}' })
  assert.equal(proxied.status, 200)
  assert.equal(seen.headers.host, `localhost:${targetPort}`)
  assert.equal(seen.headers.origin, `http://localhost:${targetPort}`)
  assert.equal(seen.headers.referer, `http://localhost:${targetPort}/page?q=2`)
  assert.equal(seen.headers.cookie, 'other=1', 'the pairing cookie is stripped')
  for (const h of ['x-forwarded-for', 'x-forwarded-host', 'forwarded', 'x-real-ip', 'sec-fetch-site', 'x-local-session', 'x-forwarded-proto']) assert.equal(seen.headers[h], undefined, h)

  // X-Local-Session is added by the proxy, only on the local-session call.
  await request(phonePort, { method: 'POST', path: '/api/auth/local-session', headers: { origin: phoneOrigin, cookie } })
  assert.equal(seen.headers['x-local-session'], '1')
  await request(phonePort, { method: 'GET', path: '/api/auth/local-session', headers: { cookie } })
  assert.equal(seen.headers['x-local-session'], undefined)

  // Proxy refuses: no cookie, another origin, wrong host.
  seen = null
  assert.equal((await request(phonePort, { path: '/' })).status, 401)
  assert.equal((await request(phonePort, { method: 'POST', path: '/api/x', headers: { origin: 'https://evil.example', cookie } })).status, 403)
  assert.equal((await request(phonePort, { path: '/', headers: { host: `rebind.example:${phonePort}`, cookie } })).status, 421)
  assert.equal(seen, null, 'nothing reached the app')

  // Revoke: the cookie stops working everywhere.
  remote.revoke(remote.status().devices[0].id)
  assert.equal((await request(port, { method: 'POST', path: '/rpc', headers: { 'content-type': 'application/json', origin, cookie }, body: '{}' })).status, 401)
  assert.equal((await request(phonePort, { path: '/', headers: { cookie } })).status, 401)

  // Rate limit: 5 wrong codes from one address, then 429 even for the right one.
  const fresh = remote.newCode().code
  for (let i = 0; i < 5; i++) {
    assert.equal((await request(port, { method: 'POST', path: '/pair', headers: { 'content-type': 'application/json', origin }, body: JSON.stringify({ code: 'WRONGCOD' }) })).status, 401)
  }
  assert.equal((await request(port, { method: 'POST', path: '/pair', headers: { 'content-type': 'application/json', origin }, body: JSON.stringify({ code: fresh }) })).status, 429)
})

test('certificate is reused and names the address', async () => {
  const store = new Map()
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'atrium-remote-'))
  const mk = () => new RemoteServer({ api: { call: async () => null, subscribe: () => () => {} }, port: 0, getApps: () => [], dataDir,
    secrets: { get: k => store.get(k) || null, set: (k, v) => store.set(k, v) }, listInterfaces: () => [{ address: '127.0.0.1', name: 'test' }] })
  const a = mk(); const s1 = await a.start('127.0.0.1'); await a.stop()
  const b = mk(); const s2 = await b.start('127.0.0.1'); await b.stop()
  assert.equal(s1.fingerprint, s2.fingerprint)
  const x = new (require('crypto').X509Certificate)(store.get('phone:tlsCert'))
  assert.match(x.subjectAltName, /IP Address:127\.0\.0\.1/)
  fs.rmSync(dataDir, { recursive: true, force: true })
})
