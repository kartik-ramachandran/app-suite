// Atrium (the App Launcher) — Electron main process.
//
// One API (`call`) serves both the desktop window (over IPC) and phones (over
// remote.js). Anything that arrives from a phone is marked remote and gets the
// stricter rules: only the desktop can change settings or turn phone access on/off.
//
// Desktop extras live here too: the tray (tray.js), apps opened as tabs inside
// the launcher window (or, on request, in a window of their own), notifications when an app is ready or fails, and the window's size
// and position remembered between runs.
//
// Warm-up (warmup.js): as soon as the launcher opens, every app is got ready
// in the background, so Open is instant rather than a wait.
const { app, BrowserWindow, WebContentsView, ipcMain, shell, Menu, Notification, nativeImage, session, dialog } = require('electron')
const { execFile } = require('child_process')
const path = require('path')
const fs = require('fs')
const { loadApps, prepareApps } = require('./apps')
// Installed from the installer (code inside app.asar), not run from the source folder.
// app.isPackaged can't tell: it is also true for the branded Atrium.exe a source run uses.
const INSTALLED = /[\\/]app\.asar([\\/]|$)/i.test(__dirname)
const { ProcessManager, listeners: portListeners, killTree } = require('./processes')
const { seal, open: unseal, needsSealing, SecretFile } = require('./secrets')
const { LocalClaude, findClaude } = require('./local-claude')
const { McpHub, ExposedServer } = require('./mcp')
const { randomBytes } = require('crypto')
const { testAi } = require('./ai-test')
const { RemoteServer, PHONE_PORT_OFFSET } = require('./remote')
const { LauncherTray } = require('./tray')
const { WarmUp } = require('./warmup')
const { pickSource } = require('./capture-picker')

// The app is called Atrium, but its data (settings, every app's database)
// stays in the folder it has always used, so renaming loses nothing.
// (An explicit --user-data-dir wins: a separate profile, e.g. to try a copy alongside.)
if (!app.commandLine.hasSwitch('user-data-dir')) app.setPath('userData', path.join(app.getPath('appData'), 'App Launcher'))

// One launcher per computer: a second launch just brings this one forward.
if (!app.requestSingleInstanceLock()) {
  app.quit()
  process.exit(0)
}

let win = null
let apps = []
const appWindows = new Map() // slug -> BrowserWindow
const listeners = new Set()
const emit = msg => {
  for (const fn of listeners) { try { fn(msg) } catch { /* a closed phone stream */ } }
  if (win && !win.isDestroyed()) win.webContents.send('launcher:event', msg)
  if (msg.type === 'apps') { tray?.update(); watchReadiness() }
}

// ── Settings (AI keys for the apps, phone options, pins) ───────────────────
// Stored in the user's own app-data folder, never in the repo. AI keys are
// handed to each app's backend as environment variables when it starts.
const dataFile = name => path.join(app.getPath('userData'), name)
const DEFAULT_SETTINGS = {
  ai: { preferred: 'Claude', anthropicKey: '', anthropicModel: '', azureEndpoint: '', azureKey: '', azureDeployment: '', openaiKey: '', openaiModel: '',
        ollamaEnabled: false, ollamaUrl: '', ollamaModel: '' },
  phone: {},
  // Atrium starts with Windows (hidden in the tray) so background work — the
  // knowledge graph reading your folders, apps kept ready — carries on.
  desktop: { notify: true, closeToTray: true, warmUp: true, openAtLogin: true },
  // Where every app keeps its SQLite database and saved files (null = the default
  // folder in Atrium's data), and where files saved from the apps go.
  dataDir: null,
  downloads: { dir: null, ask: false },
  // MCP servers the apps may use (Settings → Integrations; see mcp.js).
  mcp: { servers: [], expose: { enabled: false, key: '', shareConnected: false } },
  // Folders on this computer read into the knowledge graph (Settings → Knowledge).
  knowledge: { folders: [] },
  pins: [],
  setupDone: false, // the guided "Let's get you started" was finished or skipped
  recent: [], // slugs, most recently opened first — warm-up does these early
}
// Secrets inside settings (AI keys, MCP credentials, the MCP expose key) are
// encrypted at rest with safeStorage (secrets.js); in memory they are plain.
function mapSecrets(s, fn) {
  const out = structuredClone(s)
  for (const k of ['anthropicKey', 'azureKey', 'openaiKey']) out.ai[k] = fn(out.ai[k] || '')
  out.mcp.expose.key = fn(out.mcp.expose.key || '')
  out.mcp.servers = out.mcp.servers.map(x => ({ ...x, env: fn(x.env || ''), headers: fn(x.headers || '') }))
  return out
}
function loadSettings() {
  let stored
  try { stored = readSettingsFile() } catch { return structuredClone(DEFAULT_SETTINGS) }
  // Migrate: values saved before encryption get encrypted now.
  let plaintext = false
  mapSecrets(stored, v => { if (needsSealing(v)) plaintext = true; return v })
  const s = mapSecrets(stored, unseal)
  if (plaintext) { try { saveSettings(s) } catch { /* next save */ } }
  return s
}
function readSettingsFile() {
  {
    const saved = JSON.parse(fs.readFileSync(dataFile('settings.json'), 'utf8'))
    // Older settings files lack newer fields (e.g. Ollama, pins); fill them from the defaults.
    return {
      ...DEFAULT_SETTINGS, ...saved,
      ai: { ...DEFAULT_SETTINGS.ai, ...(saved.ai || {}) },
      phone: {},
      desktop: { ...DEFAULT_SETTINGS.desktop, ...(saved.desktop || {}) },
      dataDir: typeof saved.dataDir === 'string' && saved.dataDir ? saved.dataDir : null,
      downloads: { ...DEFAULT_SETTINGS.downloads, ...(saved.downloads || {}) },
      mcp: { servers: Array.isArray(saved.mcp?.servers) ? saved.mcp.servers : [], expose: { enabled: false, key: '', shareConnected: false, ...(saved.mcp?.expose || {}) } },
      knowledge: { folders: Array.isArray(saved.knowledge?.folders) ? saved.knowledge.folders.filter(f => typeof f === 'string') : [] },
      pins: Array.isArray(saved.pins) ? saved.pins.filter(s => typeof s === 'string') : [],
      recent: Array.isArray(saved.recent) ? saved.recent.filter(s => typeof s === 'string').slice(0, 50) : [],
    }
  }
}
function saveSettings(s) {
  const file = dataFile('settings.json')
  fs.mkdirSync(path.dirname(file), { recursive: true })
  fs.writeFileSync(`${file}.tmp`, JSON.stringify(mapSecrets(s, seal), null, 2), { mode: 0o600 })
  fs.renameSync(`${file}.tmp`, file)
}
let settings = null
// Per-app JWT signing keys and the phone-access TLS key, encrypted (secrets.js).
let appSecrets = null
/** The app's own JWT signing key: random, made once, kept — so sessions survive a restart. */
const jwtKeyFor = slug => appSecrets.getOrCreate(`jwt:${slug}`)

// "Claude on this computer" (local-claude.js): used when chosen, and also when
// Claude is the choice but no Claude key was given — so a computer with Claude
// Code signed in needs no setup at all.
function useLocalClaude() {
  const a = settings.ai
  if (!localClaude?.ready) return false
  return a.preferred === 'ClaudeLocal' || (a.preferred === 'Claude' && !a.anthropicKey)
}

/** Everything one app's service is started with: AI settings, plus its own way into the MCP gateway. */
// Jwt__Key: one persistent random key per app (encrypted at rest), so the owner
// session the app's screens hold stays valid across restarts of its service.
const appEnv = a => ({
  ...aiEnv(), ...(mcp ? mcp.envFor(a.slug) : {}), ...(a.slug === 'pdf-services' ? pdfMcpEnv() : {}),
  // Backup & Restore needs every app's ports to tell which ones are running.
  ...(a.slug === 'backup-restore' ? { ATRIUM_APP_PORTS: JSON.stringify(Object.fromEntries(apps.map(x => [x.slug, [x.bePort, x.fePort]]))) } : {}),
  Jwt__Key: jwtKeyFor(a.slug),
})

// PDF Services has MCP tools of its own (pdf_convert, pdf_edit, pdf_text…).
// Atrium switches them on with a key that changes every session, working on
// the saved-files folder, and offers them to outside AI tools (ExposedServer).
const PDF_MCP_KEY = randomBytes(24).toString('hex')
const pdfMcpEnv = () => ({ Mcp__ApiKey: PDF_MCP_KEY, Mcp__WorkspaceRoot: downloadsDir() })
function pdfMcpServer() {
  const a = apps.find(x => x.slug === 'pdf-services')
  if (!a || procs.state(a.slug, 'be') !== 'running') return null
  return { id: 'atrium-pdf-services', name: 'PDF Services', type: 'url', url: `http://localhost:${a.bePort}/mcp`, headers: `Authorization: Bearer ${PDF_MCP_KEY}`, enabled: true }
}

// The tools Atrium itself offers to outside AI tools.
const appArg = { type: 'object', properties: { app: { type: 'string', description: 'The app’s name or id, e.g. "PDF Services" or "pdf-services".' } }, required: ['app'] }
const findApp = name => {
  const n = String(name || '').trim().toLowerCase()
  const a = apps.find(x => x.slug === n || x.title.toLowerCase() === n) || apps.find(x => x.title.toLowerCase().includes(n))
  if (!a) throw new Error(`There’s no app called “${name}”. Use list_apps to see them.`)
  return a
}
const stateWord = a => ({ running: 'ready', starting: 'getting ready', stopped: 'not started', failed: 'couldn’t start' })[combined({ backend: procs.state(a.slug, 'be'), frontend: procs.state(a.slug, 'fe') })]
const ATRIUM_TOOLS = [
  { name: 'list_apps', description: 'List the apps in Atrium, what each does, and whether it is ready.', inputSchema: { type: 'object', properties: {} },
    run: () => apps.map(a => `${a.title} (${a.slug}) — ${stateWord(a)}. ${a.blurb}`).join(String.fromCharCode(10)) },
  { name: 'open_app', description: 'Open an app in the Atrium window on this computer (starting it if needed).', inputSchema: appArg,
    run: ({ app: name }) => { const a = findApp(name); launch(a); return `Opening ${a.title} in Atrium.` } },
  { name: 'start_app', description: 'Start an app in the background so it is ready, without opening it.', inputSchema: appArg,
    run: ({ app: name }) => { const a = findApp(name); launch(a, { open: false }); return `${a.title} is getting ready.` } },
  // Restart stops only Atrium's own copy of the app; it never stops another program.
  { name: 'restart_app', description: 'Restart an app fresh.', inputSchema: appArg,
    run: async ({ app: name }) => { const a = findApp(name); await procs.restart(a, appEnv(a)); return `${a.title} is restarting.` } },
]

/** What Settings shows about Atrium's own MCP server. */
function exposeView() {
  const x = settings.mcp.expose
  return { enabled: !!x.enabled, running: !!exposed?.running, url: exposed?.url, key: x.enabled ? x.key : '', shareConnected: !!x.shareConnected, error: exposeError }
}
let exposeError = null
async function applyExpose() {
  exposeError = null
  try {
    if (settings.mcp.expose.enabled) {
      await exposed.start()
      // Its PDF tools need PDF Services running.
      const pdf = apps.find(a => a.slug === 'pdf-services')
      if (pdf && procs.state(pdf.slug, 'be') === 'stopped') launch(pdf, { open: false })
    } else await exposed.stop()
  } catch (err) { exposeError = err.message }
}

function aiEnv() {
  const a = settings.ai, env = {}
  const set = (k, v) => { if (v && String(v).trim()) env[k] = String(v).trim() }
  set('AI__PreferredProvider', a.preferred === 'ClaudeLocal' ? 'Claude' : a.preferred)
  if (useLocalClaude()) {
    // The apps' own Claude client, pointed at the launcher's local bridge.
    env.Anthropic__ApiKey = localClaude.key
    env.Anthropic__BaseUrl = localClaude.url
  } else set('Anthropic__ApiKey', a.anthropicKey)
  set('Anthropic__Model', a.anthropicModel)
  set('AzureOpenAI__Endpoint', a.azureEndpoint); set('AzureOpenAI__ApiKey', a.azureKey); set('AzureOpenAI__DeploymentName', a.azureDeployment)
  set('OpenAI__ApiKey', a.openaiKey); set('OpenAI__DefaultModel', a.openaiModel)
  // A local model through Ollama: no key, nothing leaves this computer.
  if (a.ollamaEnabled) {
    env.Ollama__Enabled = 'true'; set('Ollama__BaseUrl', a.ollamaUrl); set('Ollama__Model', a.ollamaModel)
    // The Local Models app's "Use for all apps" choice wins over the Settings model.
    const chosen = localModelsChoice()
    if (chosen) env.Ollama__Model = chosen
  }
  return env
}

/** The model the Local Models app chose for every app, if it saved a valid one. */
const LOCAL_MODELS_CHOICE = () => path.join(dataRoot(), 'local-models', 'use-for-all-apps.json')
function localModelsChoice() {
  try {
    const model = JSON.parse(fs.readFileSync(LOCAL_MODELS_CHOICE(), 'utf8'))?.model
    return typeof model === 'string' && /^[A-Za-z0-9][A-Za-z0-9._:/-]{0,199}$/.test(model) ? model : null
  } catch { return null }
}

// Never send keys back to the UI — only whether each one is set.
function publicSettings() {
  const a = settings.ai
  return {
    ai: {
      preferred: useLocalClaude() ? 'ClaudeLocal' : a.preferred,
      localClaude: { ...localClaude.state, ready: localClaude.ready },
      anthropicModel: a.anthropicModel, azureEndpoint: a.azureEndpoint, azureDeployment: a.azureDeployment, openaiModel: a.openaiModel,
      ollamaEnabled: !!a.ollamaEnabled, ollamaUrl: a.ollamaUrl, ollamaModel: a.ollamaModel,
      hasAnthropicKey: !!a.anthropicKey, hasAzureKey: !!a.azureKey, hasOpenaiKey: !!a.openaiKey,
    },
    phone: settings.phone,
    desktop: settings.desktop,
    downloads: { dir: downloadsDir(), ask: !!settings.downloads.ask },
  }
}

// Is Ollama running here, and which models has it pulled? Asked from Settings.
// Only a loopback address is checked, so this can't be used to probe the network.
async function ollamaStatus(url) {
  let base
  try {
    base = new URL((url || settings.ai.ollamaUrl || 'http://localhost:11434').trim())
  } catch { return { running: false, error: 'That address isn’t valid.' } }
  if (!['localhost', '127.0.0.1', '[::1]'].includes(base.hostname)) {
    return { running: false, error: 'Only an Ollama on this computer (localhost) can be checked.' }
  }
  try {
    const res = await fetch(new URL('/api/tags', base), { signal: AbortSignal.timeout(2500) })
    if (!res.ok) return { running: false, error: `Ollama answered ${res.status}.` }
    const data = await res.json()
    return { running: true, models: (data.models || []).map(m => m.name).sort() }
  } catch {
    return { running: false, error: 'Ollama isn’t running. Install it from ollama.com and open it.' }
  }
}

// ── Services ────────────────────────────────────────────────────────────────
let procs, remote, tray, warmup, localClaude, mcp, exposed

// Apps that are part of Atrium itself rather than cards on the Apps page.
const BUILT_IN = new Set(['cosmos'])

function appView(a) {
  return {
    builtIn: BUILT_IN.has(a.slug),
    slug: a.slug, title: a.title, blurb: a.blurb, icon: a.icon, fePort: a.fePort, bePort: a.bePort,
    palette: a.palette, exists: a.exists, ready: !!(a.published || (a.backend && a.frontend)), installed: a.installed || !!a.published,
    url: appUrl(a), pinned: settings.pins.includes(a.slug),
    // 'published' (a Release build from scripts/build-apps.mjs) or 'dev' (dotnet run + Vite).
    mode: runMode(a), uiPort: uiPort(a),
    backend: procs.state(a.slug, 'be'), frontend: procs.state(a.slug, 'fe'),
    opening: pendingOpen.has(a.slug), problem: problemFor(a),
    portBusy: portBusy.get(a.slug) || null,
    warming: warmup.isWarming(a.slug), queued: warmup.isQueued(a.slug),
    // On the phone the app opens at this port on Atrium's Wi-Fi address (remote.js).
    phonePort: a.fePort + PHONE_PORT_OFFSET, homePath: a.homePath || '/',
  }
}

// ── One-click open, and plain-language problems ────────────────────────────
// The people using this aren't developers: they press Open and expect the app.
// `launch` starts whatever isn't running and opens the app's window by itself
// once it answers. If it can't start, problemFor() says why in plain words,
// with a fix where there is one, instead of an exit code.
const pendingOpen = new Set()  // slugs to open as soon as they're ready
const startErrors = new Map()  // slug -> message from a start that threw
const tellWhenReady = new Set() // started by the person but not opened (phone, tray, Restart): notify

const PROBLEMS = [
  { test: /spawn dotnet ENOENT|'dotnet' is not recognized|dotnet: (command )?not found/i,
    text: 'This computer needs Microsoft .NET to run the apps.', fix: { label: 'Download .NET 10 SDK', url: 'https://dotnet.microsoft.com/download/dotnet/10.0' } },
  { test: /'npm' is not recognized|spawn npm ENOENT|npm: (command )?not found/i,
    text: 'This computer needs Node.js to run the apps.', fix: { label: 'Download Node.js', url: 'https://nodejs.org/en/download' } },
  { test: /npm install failed|ENOTFOUND|ETIMEDOUT|EAI_AGAIN|ECONNRESET/i,
    text: 'Setting the app up for the first time needs the internet. Check your connection and try again.' },
  { test: /NETSDK1045|does not support targeting \.NET|requires \.NET|framework 'Microsoft\.(AspNetCore|NETCore)\.App', version '10/i,
    text: 'This app needs a .NET version this computer doesn’t have yet.', fix: { label: 'Download .NET 10 SDK', url: 'https://dotnet.microsoft.com/download/dotnet/10.0' } },
]
// slug -> { port, holders: [{ pid, name }] } when another program holds the app's port.
const portBusy = new Map()
function notePortBusy(a, err) {
  if (err?.code === 'PORT_BUSY') portBusy.set(a.slug, { port: err.port, holders: err.holders || [] })
}
function problemFor(a) {
  const be = procs.state(a.slug, 'be'), fe = procs.state(a.slug, 'fe')
  const err = startErrors.get(a.slug)
  const busy = portBusy.get(a.slug)
  if (err && busy) {
    const who = busy.holders.length ? busy.holders.map(h => h.name.replace(/\.exe$/i, '')).join(', ') : 'another program'
    return { text: `${who} is using what this app needs to start. Close it and press Try again — or stop it from here.`, fix: null, portBusy: busy }
  }
  if (!err && be !== 'failed' && fe !== 'failed') return null
  const text = [err || '', ...procs.log(a.slug, 'be').slice(-60), ...procs.log(a.slug, 'fe').slice(-60)].join('\n')
  const known = PROBLEMS.find(p => p.test.test(text))
  return known ? { text: known.text, fix: known.fix || null } : { text: 'The app stopped unexpectedly. Try again — if it keeps happening, copy the details and send them to whoever set this up.', fix: null }
}

/** fromPhone: start only — never stops anything, not even Atrium's own copy. */
function launch(a, { open = true, fromPhone = false } = {}) {
  // A ready-built app needs only its build; from source it needs both halves.
  if (!a.published && !(a.backend && a.frontend)) throw new Error('This app’s files are missing from this computer.')
  warmup.forget(a.slug)
  if (open) noteRecent(a.slug)
  const be = procs.state(a.slug, 'be'), fe = procs.state(a.slug, 'fe')
  // Opening shows the app's tab in the launcher at once — with a "getting it
  // ready" screen until the app answers, then the app itself.
  if (open) showApp(a)
  if (be === 'running' && fe === 'running') return
  if (open) pendingOpen.add(a.slug)
  else tellWhenReady.add(a.slug)
  // Already on its way (perhaps warming up): it opens when ready. Setup-only
  // warm-up doesn't start the app, so that case goes on to start it.
  const starting = [be, fe].some(s => s === 'starting' || s === 'installing')
  if (starting && !procs.preparing.has(a.slug)) { emit({ type: 'apps' }); return }
  // Start in the background so the click returns at once; the card follows along.
  startErrors.delete(a.slug); portBusy.delete(a.slug)
  procs.start(a, appEnv(a), { onlyIfStopped: fromPhone }).catch(err => {
    pendingOpen.delete(a.slug)
    tellWhenReady.delete(a.slug)
    startErrors.set(a.slug, err.message)
    notePortBusy(a, err)
    emit({ type: 'apps' })
    notifyProblem(a)
  })
  emit({ type: 'apps' })
}

// A warm-up start: quiet (no notifications). Like every start it never takes
// a port from another program; an app whose port is busy is skipped.
// Resolves once the app's processes are up and booting.
function warmStart(a) {
  startErrors.delete(a.slug); portBusy.delete(a.slug)
  return procs.start(a, appEnv(a)).catch(err => {
    if (err.code !== 'PORT_BUSY') startErrors.set(a.slug, err.message)
    notePortBusy(a, err)
    emit({ type: 'apps' })
    throw err
  })
}

// Apps are kept ready all the time while "get every app ready" is on: Close
// restarts them, and one that crashes is started again (a few times at most,
// so an app that can't run doesn't loop forever).
const alwaysOn = () => !!settings.desktop.warmUp
function quietStart(a) {
  startErrors.delete(a.slug); portBusy.delete(a.slug)
  procs.start(a, appEnv(a)).catch(err => { startErrors.set(a.slug, err.message); notePortBusy(a, err); emit({ type: 'apps' }) })
}
const crashRestarts = new Map() // slug -> times it was restarted after crashing
const CRASH_LIMIT = 3, CRASH_WINDOW_MS = 10 * 60 * 1000
function restartAfterCrash(a) {
  if (!alwaysOn() || quitting) return
  const recent = (crashRestarts.get(a.slug) || []).filter(t => Date.now() - t < CRASH_WINDOW_MS)
  if (recent.length >= CRASH_LIMIT) return // leave it showing the problem and "Try again"
  crashRestarts.set(a.slug, [...recent, Date.now()])
  setTimeout(() => {
    if (combined({ backend: procs.state(a.slug, 'be'), frontend: procs.state(a.slug, 'fe') }) === 'failed') quietStart(a)
  }, 3000)
}

function noteRecent(slug) {
  if (settings.recent[0] === slug) return
  settings.recent = [slug, ...settings.recent.filter(s => s !== slug)].slice(0, 50)
  saveSettings(settings)
}

// Warm up when the launcher opens, once this computer has what the apps need.
async function beginWarmUp() {
  if (!settings.desktop.warmUp) return
  const req = await requirements()
  if (!req.ok) return
  // Cosmos goes first: it does background work (reading your folders and
  // apps into the knowledge graph) even when nobody has opened it.
  const first = [...BUILT_IN]
  warmup.run([...first, ...settings.pins, ...settings.recent].filter((s, i, all) => all.indexOf(s) === i))
}

// New AI keys reach running apps by restarting only their service; their
// screens, and any window showing them, stay put.
// Runs in the background, a few at a time; returns how many it's restarting.
/** Restart the apps when the Local Models app changes the model every app uses. */
function watchLocalModelsChoice() {
  let last = JSON.stringify(aiEnv())
  fs.watchFile(LOCAL_MODELS_CHOICE(), { interval: 5000 }, () => {
    const now = JSON.stringify(aiEnv())
    if (now !== last) { last = now; restartServices() }
  })
}

function restartServices() {
  const queue = apps.filter(a => procs.state(a.slug, 'be') === 'running')
  const worker = async () => { for (let a; (a = queue.shift());) await procs.restartBackend(a, appEnv(a)).catch(() => {}) }
  const count = queue.length
  for (let i = 0; i < Math.min(4, count); i++) worker()
  return count
}

// Open the launcher when the person signs in, straight to the tray.
function applyLoginItem() {
  if (!['win32', 'darwin'].includes(process.platform)) return
  const args = INSTALLED ? ['--hidden'] : [app.getAppPath(), '--hidden']
  app.setLoginItemSettings({ openAtLogin: !!settings.desktop.openAtLogin, path: brandedExe(), args })
}

// What the apps need on this computer: the .NET 10 SDK (builds and runs every
// app's service — all of them target net10.0; it includes the ASP.NET Core 10
// runtime a published build needs) and Node.js (the screens in dev mode).
// Checked once and on "Check again".
/** The .NET runtime the installer ships (resources/dotnet), so nothing needs installing first. */
function bundledDotnet() {
  if (!INSTALLED) return null
  const exe = path.join(process.resourcesPath, 'dotnet', process.platform === 'win32' ? 'dotnet.exe' : 'dotnet')
  return fs.existsSync(exe) ? exe : null
}

let requirementsCache = null
function requirements(force = false) {
  // Installed, the apps come ready-built with their own runtime: nothing to install.
  if (INSTALLED) return Promise.resolve(bundledDotnet()
    ? { ok: true, missing: [] }
    : { ok: false, missing: [{ name: 'Atrium’s app runtime is missing. Reinstall Atrium.', url: 'https://github.com/kartik-ramachandran/app-suite/releases/latest' }] })
  if (requirementsCache && !force) return requirementsCache
  const run = (cmd, args) => new Promise(resolve =>
    execFile(cmd, args, { windowsHide: true, timeout: 15000, shell: process.platform === 'win32' && cmd === 'npm' }, (err, out) => resolve(err ? null : String(out))))
  requirementsCache = Promise.all([run('dotnet', ['--list-sdks']), run('dotnet', ['--list-runtimes']), run('node', ['--version']), run('npm', ['--version'])]).then(([sdks, runtimes, node, npm]) => {
    const majors = String(sdks || '').split(/\r?\n/).map(l => Number((l.match(/^(\d+)\./) || [])[1])).filter(Boolean)
    const missing = []
    if (!majors.some(m => m >= 10)) missing.push({ name: majors.length ? '.NET 10 SDK (this computer has an older one)' : 'Microsoft .NET 10 SDK', url: 'https://dotnet.microsoft.com/download/dotnet/10.0' })
    if (!/Microsoft\.AspNetCore\.App (1\d|[2-9]\d)\./.test(String(runtimes || ''))) missing.push({ name: '.NET 10 runtime (ASP.NET Core)', url: 'https://dotnet.microsoft.com/download/dotnet/10.0' })
    if (!node || !npm) missing.push({ name: 'Node.js', url: 'https://nodejs.org/en/download' })
    return { ok: missing.length === 0, missing }
  })
  return requirementsCache
}
// A published build serves its screens from the service's own port; dev mode
// from the Vite port. A running app keeps the mode it was started in.
const runMode = a => (procs.isLive(a.slug) && procs.modes.get(a.slug)) || procs.modeOf(a)
const uiPort = a => (runMode(a) === 'published' ? a.bePort : a.fePort)
const appUrl = a => `http://localhost:${uiPort(a)}${a.homePath || '/'}`
const appOrigin = a => `http://localhost:${uiPort(a)}`

const find = slug => {
  const a = apps.find(x => x.slug === slug)
  if (!a) throw new Error('Unknown app')
  return a
}


// ── Apps in their own windows ──────────────────────────────────────────────
// Each app opens in a plain, sandboxed window with no bridge to Node. It may
// only navigate within its own localhost origin; any other link goes to the
// browser. Camera and microphone are granted to the apps' own origins only
// (the snap tools take photos; Book Reader and Meeting Manager use audio).
const APP_PARTITION = 'persist:apps'
const ALLOWED_PERMISSIONS = new Set(['media', 'display-capture', 'clipboard-sanitized-write', 'notifications', 'fullscreen'])
const isAppOrigin = url => {
  try {
    const u = new URL(url)
    return u.protocol === 'http:' && u.hostname === 'localhost' && apps.some(a => String(uiPort(a)) === u.port)
  } catch { return false }
}

function setupAppSession() {
  const ses = session.fromPartition(APP_PARTITION)
  ses.setPermissionRequestHandler((wc, permission, done, details) =>
    done(ALLOWED_PERMISSIONS.has(permission) && isAppOrigin(details.requestingUrl || wc.getURL())))
  ses.setPermissionCheckHandler((wc, permission, origin) => ALLOWED_PERMISSIONS.has(permission) && isAppOrigin(origin))
  // Screen recording and screenshots (Signal's recorder): Electron has no
  // picker of its own, so Atrium shows one. The computer's sound comes along
  // (Windows "loopback") when the page asks for audio.
  ses.setDisplayMediaRequestHandler(async (request, callback) => {
    const origin = request.securityOrigin || request.frame?.url || ''
    if (!isAppOrigin(origin)) return callback({})
    const a = apps.find(x => origin.startsWith(appOrigin(x)))
    const source = await pickSource({ parent: win, icon: launcherIcon || undefined, appTitle: a?.title })
    if (!source) return callback({})
    callback(request.audioRequested && process.platform === 'win32' ? { video: source, audio: 'loopback' } : { video: source })
  })
  // Files saved from an app (a converted PDF, a card PNG, an export) go to the
  // saved-files folder — straight in, or via a Save dialog that starts there.
  ses.on('will-download', (_e, item) => {
    const dir = downloadsDir()
    fs.mkdirSync(dir, { recursive: true })
    if (settings.downloads.ask) item.setSaveDialogOptions({ defaultPath: path.join(dir, item.getFilename()) })
    else item.setSavePath(uniquePath(dir, item.getFilename()))
    item.once('done', (_ev, state) => {
      if (state !== 'completed' || !Notification.isSupported()) return
      const n = new Notification({ title: 'Saved', body: `${path.basename(item.getSavePath())} — click to show it in its folder.`, ...withIcon(), silent: true })
      n.on('click', () => shell.showItemInFolder(item.getSavePath()))
      n.show()
    })
  })
}

function openAppWindow(a) {
  const existing = appWindows.get(a.slug)
  if (existing && !existing.isDestroyed()) {
    if (existing.isMinimized()) existing.restore()
    existing.show(); existing.focus()
    return
  }
  const w = new BrowserWindow({
    width: 1340, height: 900, minWidth: 480, minHeight: 400,
    title: a.title, backgroundColor: '#ffffff', autoHideMenuBar: true,
    ...withIcon(),
    webPreferences: { partition: APP_PARTITION, contextIsolation: true, nodeIntegration: false, sandbox: true, backgroundThrottling: false },
  })
  const origin = appOrigin(a)
  const sameApp = url => { try { return new URL(url).origin === origin } catch { return false } }
  w.webContents.setWindowOpenHandler(({ url }) => {
    if (sameApp(url)) return { action: 'allow', overrideBrowserWindowOptions: { autoHideMenuBar: true, ...withIcon() } }
    if (/^https?:\/\//.test(url)) shell.openExternal(url)
    return { action: 'deny' }
  })
  w.webContents.on('will-navigate', (e, url) => {
    if (sameApp(url)) return
    e.preventDefault()
    if (/^https?:\/\//.test(url)) shell.openExternal(url)
  })
  // Keep the app's own page title, prefixed so the taskbar shows which app it is.
  w.on('page-title-updated', (e, title) => {
    e.preventDefault()
    w.setTitle(title && title !== a.title ? `${a.title} — ${title}` : a.title)
  })
  w.on('closed', () => appWindows.delete(a.slug))
  appWindows.set(a.slug, w)
  w.loadURL(appUrl(a))
}

// ── Apps inside the launcher window ────────────────────────────────────────
// Opening an app turns the launcher into that app: a slim bar on top (back to
// all apps, a tab per opened app) drawn by the renderer, and the app's page
// in a WebContentsView filling the space below it. The view has the same
// sandbox, origin lock and permissions as an app window.
const tabs = new Map()   // slug -> { view: WebContentsView | null, attached: boolean }
let activeTab = null     // slug shown, or null for the launcher's own pages
let stageBounds = null   // where the renderer left room for the app (CSS px)

function makeAppContents(a, webContents, onTitle) {
  const origin = appOrigin(a)
  const sameApp = url => { try { return new URL(url).origin === origin } catch { return false } }
  webContents.setWindowOpenHandler(({ url }) => {
    if (sameApp(url)) return { action: 'allow', overrideBrowserWindowOptions: { autoHideMenuBar: true, ...withIcon() } }
    if (/^https?:\/\//.test(url)) shell.openExternal(url)
    return { action: 'deny' }
  })
  webContents.on('will-navigate', (e, url) => {
    if (sameApp(url)) return
    e.preventDefault()
    if (/^https?:\/\//.test(url)) shell.openExternal(url)
  })
  webContents.on('page-title-updated', (e, title) => onTitle(title && title !== a.title ? `${a.title} — ${title}` : a.title))
}

function tabsState() {
  return {
    active: activeTab,
    tabs: [...tabs.keys()].map(slug => {
      const a = apps.find(x => x.slug === slug)
      return a ? { slug, title: a.title, icon: a.icon, palette: a.palette, loading: !tabs.get(slug).ready } : null
    }).filter(Boolean),
  }
}
function sendTabs() {
  if (win && !win.isDestroyed()) win.webContents.send('launcher:event', { type: 'tabs', ...tabsState() })
  if (win && !win.isDestroyed()) win.setTitle(activeTab ? `${find(activeTab).title} — Atrium` : 'Atrium')
}

function showApp(a) {
  if (!tabs.has(a.slug)) tabs.set(a.slug, { view: null, attached: false })
  activeTab = a.slug
  showLauncher()
  ensureView(a)
  layoutTabs()
  sendTabs()
}

/** Create the app's view once the app answers. */
function ensureView(a) {
  const t = tabs.get(a.slug)
  if (!t || t.view) return
  if (procs.state(a.slug, 'be') !== 'running' || procs.state(a.slug, 'fe') !== 'running') return
  const view = new WebContentsView({
    webPreferences: { partition: APP_PARTITION, contextIsolation: true, nodeIntegration: false, sandbox: true, backgroundThrottling: false },
  })
  view.setBackgroundColor('#ffffff')
  makeAppContents(a, view.webContents, title => { if (activeTab === a.slug && win && !win.isDestroyed()) win.setTitle(title) })
  t.view = view
  t.ready = false
  // The app is shown only once its page has loaded and settled: on a first
  // visit the dev server rebuilds and reloads the page, and its first requests
  // can fail while that happens. Until then the tab keeps its "getting it
  // ready" screen; a load that fails is quietly tried again.
  const wc = view.webContents
  let settle = null, tries = 0
  const reveal = () => {
    if (t.ready || view.webContents.isDestroyed()) return
    t.ready = true
    pendingOpen.delete(a.slug)
    layoutTabs(); sendTabs()
  }
  wc.on('did-start-navigation', (_e, _url, inPlace, isMainFrame) => { if (isMainFrame && !inPlace) clearTimeout(settle) })
  wc.on('did-finish-load', () => { clearTimeout(settle); settle = setTimeout(reveal, 1200) })
  wc.on('did-fail-load', (_e, code, _desc, _url, isMainFrame) => {
    if (!isMainFrame || code === -3 /* aborted by a newer load */) return
    clearTimeout(settle)
    if (++tries <= 15) setTimeout(() => { if (!wc.isDestroyed()) wc.loadURL(appUrl(a)) }, 1000)
    else reveal() // show whatever there is rather than wait forever
  })
  // Never leave someone staring at the loading screen.
  setTimeout(reveal, 45000)
  wc.loadURL(appUrl(a))
}

function layoutTabs() {
  if (!win || win.isDestroyed()) return
  for (const [slug, t] of tabs) {
    if (!t.view) continue
    const show = slug === activeTab && t.ready && stageBounds && win.isVisible()
    if (show) {
      if (!t.attached) { win.contentView.addChildView(t.view); t.attached = true; t.view.webContents.focus() }
      t.view.setBounds(stageBounds)
    } else if (t.attached) {
      win.contentView.removeChildView(t.view); t.attached = false
    }
  }
}

function closeTab(slug) {
  const t = tabs.get(slug)
  if (!t) return
  if (t.view) {
    if (t.attached && win && !win.isDestroyed()) win.contentView.removeChildView(t.view)
    t.view.webContents.close()
  }
  tabs.delete(slug)
  pendingOpen.delete(slug)
  if (activeTab === slug) activeTab = null
  layoutTabs()
  sendTabs()
}

function closeAppWindow(slug) {
  const w = appWindows.get(slug)
  if (w && !w.isDestroyed()) w.close()
}

// ── Notifications: tell me when an app is ready, or when it fails ──────────
// Only for apps the person started without opening (from the phone, the tray
// or Restart), and only while the launcher window isn't the one in front
// (there the card itself already shows it). Opened apps just appear.
const lastState = new Map() // slug -> 'stopped' | 'starting' | 'running' | 'failed'
function combined(view) {
  const s = [view.backend, view.frontend]
  if (s.includes('failed')) return 'failed'
  if (s.every(x => x === 'running')) return 'running'
  if (s.every(x => x === 'stopped')) return 'stopped'
  return 'starting'
}
function watchReadiness() {
  for (const a of apps) {
    const view = appView(a)
    const now = combined(view)
    const before = lastState.get(a.slug) || 'stopped'
    lastState.set(a.slug, now)
    // Running after all (e.g. a second start succeeded): any start error is stale.
    if (now === 'running' && startErrors.delete(a.slug)) emit({ type: 'apps' })
    if (now === 'running' && tabs.has(a.slug) && !tabs.get(a.slug).view) {
      // Opened with one click: the app appearing in its tab is the "it's ready" signal.
      ensureView(a)
      layoutTabs()
      sendTabs()
      continue
    }
    // A running app that falls over is started again by itself.
    if (now === 'failed' && before === 'running') restartAfterCrash(a)
    if (now === 'failed' && pendingOpen.delete(a.slug)) { notifyProblem(a); continue }
    if (before !== 'starting' || now === 'starting' || now === 'stopped') continue
    // Warm-up starts are quiet: the card shows how it went.
    if (!tellWhenReady.delete(a.slug)) continue
    if (now === 'failed') { notifyProblem(a); continue }
    if (!settings.desktop.notify || !Notification.isSupported()) continue
    if (win && !win.isDestroyed() && win.isFocused()) continue
    const n = new Notification({ title: `${a.title} is ready`, body: 'Click to open it.', ...withIcon(), silent: true })
    n.on('click', () => showApp(a))
    n.show()
  }
}

function notifyProblem(a) {
  if (!settings.desktop.notify || !Notification.isSupported()) return
  if (win && !win.isDestroyed() && win.isFocused()) return
  const n = new Notification({ title: `${a.title} couldn’t start`, body: problemFor(a)?.text || 'Open Atrium to try again.', ...withIcon() })
  n.on('click', () => showLauncher())
  n.show()
}

// ── Integrations: MCP servers ──────────────────────────────────────────────
// Secrets (environment values, header values) never go back to the window:
// it sees "KEY=••••••", and a line saved back unchanged keeps the old value.
const MASK = '••••••'
const lines = text => String(text || '').split(/\r?\n/)
const maskLines = (text, sep) => lines(text).filter(l => l.trim()).map(l => {
  const i = l.indexOf(sep)
  return i > 0 && l.slice(i + 1).trim() ? `${l.slice(0, i).trim()}${sep === ':' ? ': ' : '='}${MASK}` : l.trim()
}).join('\n')
function mergeLines(text, oldText, sep) {
  const old = {}
  for (const l of lines(oldText)) { const i = l.indexOf(sep); if (i > 0) old[l.slice(0, i).trim()] = l.slice(i + 1).trim() }
  return lines(text).filter(l => l.trim()).map(l => {
    const i = l.indexOf(sep)
    if (i <= 0) return l.trim()
    const key = l.slice(0, i).trim(), val = l.slice(i + 1).trim()
    return `${key}${sep === ':' ? ': ' : '='}${val === MASK ? (old[key] ?? '') : val}`
  }).join('\n')
}
/** A server as the window may see it. */
function mcpView() {
  return {
    gateway: mcp?.url || null,
    expose: exposeView(),
    servers: settings.mcp.servers.map(x => ({
      id: x.id, name: x.name, type: x.type, command: x.command || '', args: x.args || '', url: x.url || '',
      env: maskLines(x.env, '='), headers: maskLines(x.headers, ':'), enabled: x.enabled !== false, apps: x.apps || 'all',
      status: mcp?.statusOf(x.id) || null,
    })),
  }
}
/** A server from the window, checked and with its secrets merged back in. */
function mcpMerge(input) {
  const old = settings.mcp.servers.find(x => x.id === input.id)
  const name = String(input.name || '').trim().slice(0, 60)
  if (!name) throw new Error('Give it a name, such as “Files” or “GitHub”.')
  const type = input.type === 'url' ? 'url' : 'command'
  const known = new Set(apps.map(a => a.slug))
  return {
    id: old?.id || `mcp_${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}`,
    name, type,
    command: type === 'command' ? String(input.command || '').trim() : '',
    args: type === 'command' ? String(input.args || '').trim() : '',
    env: type === 'command' ? mergeLines(input.env, old?.env, '=') : '',
    url: type === 'url' ? String(input.url || '').trim() : '',
    headers: type === 'url' ? mergeLines(input.headers, old?.headers, ':') : '',
    enabled: input.enabled !== false,
    apps: Array.isArray(input.apps) ? input.apps.filter(s => known.has(s)) : 'all',
  }
}

// ── Your data ──────────────────────────────────────────────────────────────
// Everything the apps save stays on this computer: each app has its own folder
// in the data folder, with its SQLite database (app.db) and the files it saves.
// Settings shows where, how big, and lets people open, move or clear it.
const defaultDataRoot = () => path.join(app.getPath('userData'), 'app-data')
const dataRoot = () => settings.dataDir || defaultDataRoot()
const downloadsDir = () => settings.downloads.dir || path.join(app.getPath('downloads'), 'Atrium')

function uniquePath(dir, name) {
  const ext = path.extname(name), base = path.basename(name, ext)
  let p = path.join(dir, name)
  for (let i = 2; fs.existsSync(p); i++) p = path.join(dir, `${base} (${i})${ext}`)
  return p
}

async function folderSize(dir) {
  let total = 0
  let entries = []
  try { entries = await fs.promises.readdir(dir, { withFileTypes: true }) } catch { return 0 }
  for (const e of entries) {
    const p = path.join(dir, e.name)
    if (e.isDirectory()) total += await folderSize(p)
    else { try { total += (await fs.promises.stat(p)).size } catch { /* gone */ } }
  }
  return total
}

async function dataInfo() {
  const root = dataRoot()
  const list = await Promise.all(apps.map(async a => ({
    slug: a.slug, title: a.title, icon: a.icon, palette: a.palette,
    size: await folderSize(path.join(root, a.slug)),
  })))
  return {
    dir: root, isDefault: !settings.dataDir,
    apps: list, total: list.reduce((n, a) => n + a.size, 0),
    downloads: { dir: downloadsDir(), ask: !!settings.downloads.ask },
  }
}

async function confirmBox(message, detail, action) {
  const r = await dialog.showMessageBox(win && !win.isDestroyed() ? win : undefined, {
    type: 'warning', buttons: [action, 'Cancel'], defaultId: 1, cancelId: 1, noLink: true, title: 'Atrium', message, detail,
  })
  return r.response === 0
}

// Remove a folder's contents, a few tries: a just-stopped app can hold its
// database open for a moment.
async function emptyFolder(dir) {
  for (let i = 0; i < 8; i++) {
    try {
      await fs.promises.rm(dir, { recursive: true, force: true })
      await fs.promises.mkdir(dir, { recursive: true })
      return
    } catch { await new Promise(r => setTimeout(r, 500)) }
  }
  throw new Error('Some of it is still in use. Close the app and try again.')
}

/** Close every app (tabs, windows, processes) before touching the data folder. */
async function closeEverything() {
  warmup.cancel()
  pendingOpen.clear(); tellWhenReady.clear(); startErrors.clear()
  for (const slug of [...appWindows.keys()]) closeAppWindow(slug)
  for (const slug of [...tabs.keys()]) closeTab(slug)
  await procs.stopAll()
}

// ── Knowledge folders ──────────────────────────────────────────────────────
// The list lives in Atrium's settings; Cosmos reads it from
// knowledge-folders.json in its data folder (rewriting the file starts a read)
// and reports progress in knowledge-folders-status.json.
const knowledgeDir = () => path.join(dataRoot(), 'cosmos')
function writeKnowledgeConfig() {
  try {
    fs.mkdirSync(knowledgeDir(), { recursive: true })
    fs.writeFileSync(path.join(knowledgeDir(), 'knowledge-folders.json'),
      JSON.stringify({ folders: settings.knowledge.folders, savedAt: new Date().toISOString() }, null, 2))
  } catch { /* shown as "not read yet" */ }
}
function knowledgeView() {
  let status = null
  try { status = JSON.parse(fs.readFileSync(path.join(knowledgeDir(), 'knowledge-folders-status.json'), 'utf8')) } catch { /* not read yet */ }
  return {
    folders: settings.knowledge.folders.map(p => {
      let full = p
      try { full = fs.realpathSync.native(p) } catch { /* missing */ }
      const s = status?.folders?.find(f => [p, full].some(x => (f.path || '').toLowerCase() === x.toLowerCase()))
      return { path: p, exists: fs.existsSync(p), files: s?.files ?? null, error: s?.error || null }
    }),
    status,
  }
}
/** A folder can be read if it exists and isn't a whole drive or a system folder. */
function checkKnowledgeFolder(raw) {
  const trimmed = raw.trim().replace(/^"(.*)"$/, '$1')
  if (!trimmed) return { ok: false, error: 'Type or paste a folder path.' }
  if (!path.isAbsolute(trimmed)) return { ok: false, error: 'Use the full path, for example ' + path.join(app.getPath('documents'), 'Notes') + '.' }
  // The folder's full name: Windows also has short names (C:\USERS\USER~1), and
  // Cosmos reports progress under the full one.
  let p = path.resolve(trimmed)
  try { p = fs.realpathSync.native(p) } catch { /* checked below */ }
  let st = null
  try { st = fs.statSync(p) } catch { /* below */ }
  if (!st) return { ok: false, path: p, error: 'That folder can’t be found.' }
  if (!st.isDirectory()) return { ok: false, path: p, error: 'That’s a file — choose the folder it’s in.' }
  if (path.parse(p).root.toLowerCase() === (p.endsWith(path.sep) ? p : p + path.sep).toLowerCase())
    return { ok: false, path: p, error: 'That’s a whole drive — choose the folders with your documents instead.' }
  const blocked = [process.env.SystemRoot, process.env.ProgramFiles, process.env['ProgramFiles(x86)'], process.env.ProgramData, app.getPath('userData'), dataRoot()]
    .filter(Boolean).map(b => path.resolve(b).toLowerCase())
  const lower = p.toLowerCase()
  if (blocked.some(b => lower === b || lower.startsWith(b + path.sep)))
    return { ok: false, path: p, error: 'That’s a system or app folder — choose a folder with your own documents.' }
  return { ok: true, path: p }
}

async function call(method, args, { remote: fromPhone = false } = {}) {
  switch (method) {
    case 'apps': return apps.map(appView)
    // The one button: start if needed, then open when ready. From a phone it
    // only starts (apps open on the computer).
    // From a phone, launch only ever STARTS an app that isn't running: it never
    // stops or restarts anything. Every method that stops a process is desktop-only.
    case 'launch': launch(find(args[0]), { open: !fromPhone, fromPhone }); return appView(find(args[0]))
    case 'requirements': return requirements(!!args[0])
    case 'start': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const a = find(args[0])
      warmup.forget(a.slug); tellWhenReady.add(a.slug)
      startErrors.delete(a.slug); portBusy.delete(a.slug)
      try { await procs.start(a, appEnv(a)) } catch (err) { startErrors.set(a.slug, err.message); notePortBusy(a, err); throw err }
      return appView(a)
    }
    case 'restart': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const a = find(args[0])
      warmup.forget(a.slug); tellWhenReady.add(a.slug)
      startErrors.delete(a.slug); portBusy.delete(a.slug)
      try { await procs.restart(a, appEnv(a)) } catch (err) { startErrors.set(a.slug, err.message); notePortBusy(a, err); throw err }
      return appView(a)
    }
    // Another program holds this app's port: stop it — only on the desktop,
    // only after the person confirms, and only if that same process still holds it.
    case 'freePort': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const a = find(args[0])
      const busy = portBusy.get(a.slug)
      if (!busy) return { stopped: false }
      const now = await portListeners(busy.port)
      const targets = now.filter(p => busy.holders.some(h => h.pid === p.pid))
      if (!targets.length) { portBusy.delete(a.slug); startErrors.delete(a.slug); emit({ type: 'apps' }); return { stopped: false, gone: true } }
      const names = targets.map(p => `${p.name} (process ${p.pid})`).join(', ')
      if (!await confirmBox(`Stop ${names}?`,
        `It is using port ${busy.port}, which ${a.title} needs. It is not part of Atrium — stopping it may lose unsaved work in that program.\n\n${targets.map(p => p.cmd).filter(Boolean).join('\n').slice(0, 600)}`, 'Stop it')) return { stopped: false }
      await Promise.all(targets.map(p => killTree(p.pid)))
      portBusy.delete(a.slug); startErrors.delete(a.slug)
      emit({ type: 'apps' })
      return { stopped: true }
    }
    // Close: the app's tab and window close and it stops. With "get every app
    // ready" on, apps are always kept ready, so it then starts again, fresh.
    case 'stop': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const a = find(args[0])
      warmup.forget(a.slug); pendingOpen.delete(a.slug); tellWhenReady.delete(a.slug); startErrors.delete(a.slug)
      closeAppWindow(a.slug); closeTab(a.slug); await procs.stop(a.slug)
      if (alwaysOn()) quietStart(a)
      return appView(a)
    }
    case 'stopAll': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      pendingOpen.clear(); tellWhenReady.clear(); startErrors.clear()
      for (const slug of appWindows.keys()) closeAppWindow(slug)
      for (const slug of [...tabs.keys()]) closeTab(slug)
      warmup.cancel()
      await procs.stopAll()
      if (alwaysOn()) { warmup.done.clear(); beginWarmUp() }
      return true
    }
    case 'warmup': return { ...warmup.status(), alwaysOn: alwaysOn() }

    // Your data (desktop only).
    case 'dataInfo': if (fromPhone) throw new Error('Check this on the computer.'); return dataInfo()
    case 'openFolder': {
      if (fromPhone) throw new Error('Open it on the computer.')
      const which = String(args[0] || 'data')
      const dir = which === 'downloads' ? downloadsDir() : which === 'data' ? dataRoot() : path.join(dataRoot(), find(which).slug)
      fs.mkdirSync(dir, { recursive: true })
      const err = await shell.openPath(dir)
      if (err) throw new Error(err)
      return true
    }
    case 'clearAppData': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const a = find(args[0])
      if (!await confirmBox(`Clear everything ${a.title} has saved?`,
        `Its database and the files it saved are deleted from this computer. This can’t be undone.\n\n${path.join(dataRoot(), a.slug)}`, 'Clear')) return { cleared: false }
      warmup.forget(a.slug); pendingOpen.delete(a.slug); tellWhenReady.delete(a.slug); startErrors.delete(a.slug)
      closeAppWindow(a.slug); closeTab(a.slug)
      await procs.stop(a.slug)
      await emptyFolder(path.join(dataRoot(), a.slug))
      if (alwaysOn()) quietStart(a)
      return { cleared: true }
    }
    case 'clearAllData': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      if (!await confirmBox('Clear everything every app has saved?',
        `All ${apps.length} apps' databases and saved files are deleted from this computer. Your settings and AI keys stay. This can’t be undone.\n\n${dataRoot()}`, 'Clear everything')) return { cleared: false }
      await closeEverything()
      for (const a of apps) await emptyFolder(path.join(dataRoot(), a.slug))
      if (alwaysOn()) { warmup.done.clear(); beginWarmUp() }
      return { cleared: true }
    }
    case 'moveDataFolder': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const pick = await dialog.showOpenDialog(win, { title: 'Choose where Atrium keeps your data', buttonLabel: 'Keep my data here', properties: ['openDirectory', 'createDirectory'] })
      if (pick.canceled || !pick.filePaths[0]) return { moved: false }
      const from = dataRoot()
      let to = pick.filePaths[0]
      // A folder with other things in it gets an "Atrium data" folder of its own.
      if (fs.existsSync(to) && fs.readdirSync(to).length) to = path.join(to, 'Atrium data')
      const rel = path.relative(from, to)
      if (path.resolve(to) === path.resolve(from) || (!rel.startsWith('..') && !path.isAbsolute(rel))) throw new Error('Choose a folder outside the current data folder.')
      await closeEverything()
      await fs.promises.mkdir(to, { recursive: true })
      if (fs.existsSync(from)) await fs.promises.cp(from, to, { recursive: true, force: true })
      settings.dataDir = path.resolve(to) === path.resolve(defaultDataRoot()) ? null : to
      saveSettings(settings)
      procs.dataRoot = dataRoot()
      if (fs.existsSync(from)) await fs.promises.rm(from, { recursive: true, force: true }).catch(() => {})
      if (alwaysOn()) { warmup.done.clear(); beginWarmUp() }
      return { moved: true, dir: dataRoot() }
    }
    // ── Integrations (MCP servers) ──
    case 'mcpList': {
      const v = mcpView()
      // The key outside AI tools use is shown on the computer only.
      return fromPhone ? { ...v, expose: { ...v.expose, key: '' } } : v
    }
    case 'mcpSave': {
      if (fromPhone) throw new Error('Change integrations on the computer.')
      const saved = mcpMerge(args[0] || {})
      const list = settings.mcp.servers.filter(x => x.id !== saved.id)
      settings.mcp.servers = [...list, saved].sort((x, y) => x.name.localeCompare(y.name))
      saveSettings(settings)
      await mcp.sync()
      return mcpView()
    }
    case 'mcpRemove': {
      if (fromPhone) throw new Error('Change integrations on the computer.')
      settings.mcp.servers = settings.mcp.servers.filter(x => x.id !== args[0])
      saveSettings(settings)
      await mcp.sync()
      return mcpView()
    }
    // ── Knowledge: folders read into the graph ──
    case 'knowledgeFolders': return knowledgeView()
    case 'knowledgePickFolders': {
      if (fromPhone) throw new Error('Choose folders on the computer.')
      const res = await dialog.showOpenDialog(win, {
        title: 'Choose folders for your knowledge graph',
        buttonLabel: 'Add these folders',
        properties: ['openDirectory', 'multiSelections', 'dontAddToRecent'],
      })
      return res.canceled ? [] : res.filePaths
    }
    case 'knowledgeCheckFolder': {
      if (fromPhone) throw new Error('Choose folders on the computer.')
      return checkKnowledgeFolder(String(args[0] || ''))
    }
    case 'knowledgeSaveFolders': {
      if (fromPhone) throw new Error('Change folders on the computer.')
      const list = Array.isArray(args[0]) ? args[0] : []
      const folders = []
      for (const raw of list) {
        const c = checkKnowledgeFolder(String(raw || ''))
        if (c.ok && !folders.some(f => f.toLowerCase() === c.path.toLowerCase())) folders.push(c.path)
      }
      settings.knowledge.folders = folders
      saveSettings(settings)
      writeKnowledgeConfig()
      // Cosmos does the reading; make sure it's running.
      const cosmos = apps.find(a => a.slug === 'cosmos')
      if (cosmos && procs.state('cosmos', 'be') !== 'running') procs.start(cosmos, appEnv(cosmos)).catch(() => {})
      return knowledgeView()
    }
    case 'knowledgeReadNow': {
      if (fromPhone) throw new Error('Do this on the computer.')
      writeKnowledgeConfig()
      return knowledgeView()
    }
    case 'knowledgeOpenFolder': {
      if (fromPhone) throw new Error('Open it on the computer.')
      const p = settings.knowledge.folders.find(f => f === args[0])
      if (p) shell.openPath(p)
      return true
    }
    case 'mcpExpose': {
      if (fromPhone) throw new Error('Change this on the computer.')
      const o = args[0] || {}, x = settings.mcp.expose
      if (typeof o.enabled === 'boolean') x.enabled = o.enabled
      if (typeof o.shareConnected === 'boolean') x.shareConnected = o.shareConnected
      if ((x.enabled && !x.key) || o.newKey) x.key = randomBytes(24).toString('hex')
      saveSettings(settings)
      await applyExpose()
      return exposeView()
    }
    case 'mcpCheckApp': if (fromPhone) throw new Error('Check this on the computer.'); return mcp.checkAs(find(args[0]).slug)
    case 'mcpTest': {
      if (fromPhone) throw new Error('Test integrations on the computer.')
      return mcp.test(mcpMerge(args[0] || {}))
    }

    case 'chooseDownloads': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const pick = await dialog.showOpenDialog(win, { title: 'Choose where files you save from the apps go', buttonLabel: 'Save files here', defaultPath: downloadsDir(), properties: ['openDirectory', 'createDirectory'] })
      if (pick.canceled || !pick.filePaths[0]) return { changed: false }
      settings.downloads.dir = pick.filePaths[0]
      saveSettings(settings)
      return { changed: true, dir: downloadsDir() }
    }
    case 'warmupStart': if (fromPhone) throw new Error('Only the computer can do that.'); await requirements(true); warmup.done.clear(); await beginWarmUp(); return warmup.status()
    case 'warmupStop': if (fromPhone) throw new Error('Only the computer can do that.'); warmup.cancel(); return warmup.status()
    case 'logs': return { be: procs.log(args[0], 'be'), fe: procs.log(args[0], 'fe') }
    case 'openUrl': {
      // Only the download pages named in PROBLEMS / requirements().
      const url = String(args[0] || '')
      if (!['https://dotnet.microsoft.com/download/dotnet/8.0', 'https://dotnet.microsoft.com/download/dotnet/10.0', 'https://nodejs.org/en/download', 'https://claude.com/claude-code'].includes(url)) throw new Error('Not allowed')
      if (fromPhone) throw new Error('Open it on the computer.')
      await shell.openExternal(url)
      return true
    }
    case 'open': {
      if (fromPhone) throw new Error('Open apps on the computer.')
      const a = find(args[0])
      noteRecent(a.slug)
      if (args[1] === 'browser') await shell.openExternal(appUrl(a))
      else if (args[1] === 'window') { closeTab(a.slug); openAppWindow(a) }
      else showApp(a)
      return true
    }
    // The app tabs inside the launcher window (desktop only).
    case 'tabs': return tabsState()
    case 'tab': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      if (args[0] && tabs.has(args[0])) showApp(find(args[0]))
      else { activeTab = null; layoutTabs(); sendTabs() }
      return tabsState()
    }
    case 'closeTab': if (fromPhone) throw new Error('Only the computer can do that.'); closeTab(String(args[0])); return tabsState()
    case 'reloadTab': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      tabs.get(String(args[0]))?.view?.webContents.reload()
      return true
    }
    case 'stage': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const r = args[0]
      stageBounds = r && [r.x, r.y, r.width, r.height].every(Number.isFinite) && r.width > 0 && r.height > 0
        ? { x: Math.round(r.x), y: Math.round(r.y), width: Math.round(r.width), height: Math.round(r.height) } : null
      layoutTabs()
      return true
    }
    case 'pin': {
      const slug = find(args[0]).slug
      settings.pins = settings.pins.filter(s => s !== slug)
      if (args[1]) settings.pins.push(slug)
      saveSettings(settings)
      emit({ type: 'apps' })
      return settings.pins
    }
    case 'reloadApps': apps = loadApps(); return apps.map(appView)


    case 'settings': return publicSettings()
    case 'saveSettings': {
      if (fromPhone) throw new Error('Change settings on the computer.')
      const next = args[0] || {}
      const a = settings.ai
      const envBefore = JSON.stringify(aiEnv())
      const keep = (cur, v) => (v === undefined ? cur : String(v))
      // Blank key fields mean "leave as is"; the "clear" flags remove a key.
      for (const [field, clear] of [['anthropicKey', 'clearAnthropicKey'], ['azureKey', 'clearAzureKey'], ['openaiKey', 'clearOpenaiKey']]) {
        if (next.ai?.[clear]) a[field] = ''
        else if (next.ai?.[field]) a[field] = String(next.ai[field]).trim()
      }
      for (const f of ['preferred', 'anthropicModel', 'azureEndpoint', 'azureDeployment', 'openaiModel', 'ollamaUrl', 'ollamaModel']) a[f] = keep(a[f], next.ai?.[f])
      if (typeof next.ai?.ollamaEnabled === 'boolean') a.ollamaEnabled = next.ai.ollamaEnabled
      if (!['ClaudeLocal', 'Claude', 'Azure', 'OpenAI', 'Ollama'].includes(a.preferred)) a.preferred = 'Claude'
      if (typeof next.downloads?.ask === 'boolean') settings.downloads.ask = next.downloads.ask
      for (const f of ['notify', 'closeToTray', 'warmUp', 'openAtLogin']) {
        if (typeof next.desktop?.[f] === 'boolean') settings.desktop[f] = next.desktop[f]
      }
      saveSettings(settings)
      if (typeof next.desktop?.openAtLogin === 'boolean') applyLoginItem()
      if (next.desktop?.warmUp === true) beginWarmUp()
      if (next.desktop?.warmUp === false) warmup.cancel()
      // Running apps get the new keys without anyone having to close them.
      const restarted = JSON.stringify(aiEnv()) !== envBefore ? restartServices() : 0
      return { ...publicSettings(), restarted }
    }

    // Look for Claude Code again (after installing it or signing in). If that
    // changes what the apps should use, running apps switch by themselves.
    case 'localClaude': {
      if (fromPhone) throw new Error('Check on the computer.')
      const before = JSON.stringify(aiEnv())
      await localClaude.detect()
      const restarted = JSON.stringify(aiEnv()) !== before ? restartServices() : 0
      return { ...localClaude.state, ready: localClaude.ready, restarted }
    }

    // ── Guided setup ("Let's get you started") ──
    case 'setupState': {
      const [req, ollama] = await Promise.all([requirements(), ollamaStatus().catch(() => ({ running: false }))])
      const a = settings.ai
      return {
        setupDone: !!settings.setupDone,
        requirements: req,
        localClaude: { ...localClaude.state, ready: localClaude.ready },
        ollama,
        aiConfigured: !!(a.anthropicKey || a.azureKey || a.openaiKey || a.ollamaEnabled || localClaude.ready),
        preferred: useLocalClaude() ? 'ClaudeLocal' : a.preferred,
      }
    }
    // Test with what's typed so far (blank key boxes mean "the saved one").
    case 'aiTest': {
      if (fromPhone) throw new Error('Test this on the computer.')
      const d = args[0] || {}, a = settings.ai
      const pick = (k) => (typeof d[k] === 'string' && d[k].trim() ? d[k].trim() : a[k])
      return testAi({
        preferred: d.preferred || a.preferred,
        anthropicKey: pick('anthropicKey'), anthropicModel: pick('anthropicModel'),
        openaiKey: pick('openaiKey'), openaiModel: pick('openaiModel'),
        azureEndpoint: pick('azureEndpoint'), azureKey: pick('azureKey'), azureDeployment: pick('azureDeployment'),
        ollamaUrl: pick('ollamaUrl'), ollamaModel: pick('ollamaModel'),
      }, { localClaude: { ready: localClaude.ready, url: localClaude.url, key: localClaude.key, state: localClaude.state } })
    }
    case 'setupDone': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      settings.setupDone = args[0] !== false
      saveSettings(settings)
      return true
    }

    case 'ollamaStatus': if (fromPhone) throw new Error('Check Ollama on the computer.'); return ollamaStatus(args[0])

    // Phone access: everything but "am I paired" is desktop-only.
    case 'phoneStatus': return fromPhone ? { on: true, paired: true } : remote.status()
    case 'phoneStart': {
      if (fromPhone) throw new Error('Only the computer can do that.')
      const s = await remote.start(args[0] ? String(args[0]) : undefined)
      tray?.update()
      return s
    }
    case 'phoneStop': if (fromPhone) throw new Error('Only the computer can do that.'); { const s = await remote.stop(); tray?.update(); return s }
    case 'phoneNewCode': if (fromPhone) throw new Error('Only the computer can do that.'); return remote.server ? remote.newCode() : remote.status()
    case 'phoneRevoke': if (fromPhone) throw new Error('Only the computer can do that.'); remote.revoke(String(args[0] || '')); return remote.status()

    default: throw new Error(`Unknown action: ${method}`)
  }
}

// ── Icon ──────────────────────────────────────────────────────────────────
let launcherIcon = null
// Electron warns on `icon: undefined`, so the key is only present once there's an icon.
const withIcon = () => (launcherIcon ? { icon: launcherIcon } : {})
function applyIcon(img) {
  launcherIcon = img
  // macOS takes the dock icon from the bundle; setIcon is Windows/Linux only.
  if (win && !win.isDestroyed() && typeof win.setIcon === 'function') win.setIcon(img)
  tray.setImage(img)
}
// The Atrium mark. On Windows the .ico (it has real 16–256 px sizes, so the
// taskbar and tray look crisp); elsewhere the large PNG.
function bundledIcon() {
  const assets = path.join(__dirname, 'renderer', 'assets')
  for (const file of process.platform === 'win32' ? ['atrium.ico', 'atrium-icon.png'] : ['atrium-icon.png']) {
    try {
      const img = nativeImage.createFromPath(path.join(assets, file))
      if (!img.isEmpty()) return img
    } catch { /* try the next */ }
  }
  return null
}

// ── Main window ────────────────────────────────────────────────────────────
function loadBounds() {
  try {
    const b = JSON.parse(fs.readFileSync(dataFile('window.json'), 'utf8'))
    return Number.isFinite(b.width) && Number.isFinite(b.height) ? b : null
  } catch { return null }
}
let boundsTimer = null
function saveBounds() {
  clearTimeout(boundsTimer)
  boundsTimer = setTimeout(() => {
    if (!win || win.isDestroyed()) return
    const b = { ...win.getNormalBounds(), maximized: win.isMaximized() }
    try { fs.writeFileSync(dataFile('window.json'), JSON.stringify(b)) } catch { /* not worth failing over */ }
  }, 400)
}

function showLauncher() {
  if (!win || win.isDestroyed()) return createWindow()
  if (win.isMinimized()) win.restore()
  win.show(); win.focus()
}

// Something worth keeping the launcher alive for after the window closes?
const keepAlive = () => warmup.active || apps.some(a => procs.state(a.slug, 'be') !== 'stopped' || procs.state(a.slug, 'fe') !== 'stopped') || remote.status().on

let quitting = false
let toldAboutTray = false
let startHidden = process.argv.includes('--hidden') || (process.platform === 'darwin' && app.getLoginItemSettings().wasOpenedAtLogin)
function createWindow() {
  const saved = loadBounds()
  win = new BrowserWindow({
    width: saved?.width || 1320, height: saved?.height || 880, x: saved?.x, y: saved?.y,
    minWidth: 900, minHeight: 600,
    title: 'Atrium', backgroundColor: '#f2f5ee', show: false,
    ...withIcon(),
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, nodeIntegration: false, sandbox: true },
  })
  if (saved?.maximized) win.maximize()
  if (process.platform === 'win32') {
    win.setAppDetails({
      appId: APP_ID,
      // Installed, the icon is built into Atrium.exe (Windows can't read one
      // from inside the app archive); from source it's the .ico in assets.
      appIconPath: INSTALLED ? process.execPath : path.join(__dirname, 'renderer', 'assets', 'atrium.ico'),
      appIconIndex: 0,
      relaunchCommand: INSTALLED ? `"${process.execPath}"` : `"${brandedExe()}" "${__dirname}"`,
      relaunchDisplayName: 'Atrium',
    })
  }
  // Opened at sign-in: stay in the tray and warm up; the window shows when asked.
  if (!startHidden) win.once('ready-to-show', () => win.show())
  startHidden = false
  // External links open in the browser; the window never navigates away.
  win.webContents.setWindowOpenHandler(({ url }) => {
    if (/^https?:\/\//.test(url)) shell.openExternal(url)
    return { action: 'deny' }
  })
  win.webContents.on('will-navigate', e => e.preventDefault())
  for (const ev of ['resize', 'move', 'maximize', 'unmaximize']) win.on(ev, saveBounds)

  // Closing the window with apps still running hides it to the tray instead of
  // stopping them. Quit from the tray (or with nothing running) stops it all.
  win.on('close', e => {
    if (quitting || !settings.desktop.closeToTray || !tray.tray || !keepAlive()) return
    e.preventDefault()
    win.hide()
    if (!toldAboutTray && Notification.isSupported()) {
      toldAboutTray = true
      new Notification({ title: 'Still running in the tray', body: 'Your apps keep running. Quit from the tray icon to stop them all.', ...withIcon(), silent: true }).show()
    }
  })
  win.on('show', layoutTabs)
  win.on('closed', () => {
    win = null
    for (const t of tabs.values()) if (t.view) t.view.webContents.close()
    tabs.clear(); activeTab = null; stageBounds = null
  })
  win.loadFile(path.join(__dirname, 'renderer', 'index.html'))
}

// One identity for Windows (taskbar grouping, pinned icon, notifications),
// the same as the installer's, so source and installed builds agree.
const APP_ID = 'io.github.kartik-ramachandran.atrium'

// Windows takes the taskbar icon for an app identity from a Start-menu
// shortcut carrying that identity. The installer makes one; run from source
// there is none, so Windows falls back to electron.exe's icon (Electron's
// atom). This makes the same shortcut for the source run.
/**
 * The program to start Atrium with. From source, scripts/windows-branding.ps1
 * makes Atrium.exe, a copy of electron.exe carrying Atrium's icon and name, so
 * the taskbar and Task Manager show Atrium, not Electron's atom; use it when
 * it's there.
 */
function brandedExe() {
  if (INSTALLED) return process.execPath
  const branded = path.join(path.dirname(process.execPath), 'Atrium.exe')
  return fs.existsSync(branded) ? branded : process.execPath
}

function ensureSourceShortcut() {
  if (process.platform !== 'win32' || INSTALLED) return
  const link = path.join(app.getPath('appData'), 'Microsoft', 'Windows', 'Start Menu', 'Programs', 'Atrium (from source).lnk')
  const details = {
    target: brandedExe(),
    args: `"${app.getAppPath()}"`,
    cwd: app.getAppPath(),
    icon: path.join(__dirname, 'renderer', 'assets', 'atrium.ico'),
    iconIndex: 0,
    appUserModelId: APP_ID,
    description: 'Atrium — every app, one place (running from source)',
  }
  try { shell.writeShortcutLink(link, fs.existsSync(link) ? 'replace' : 'create', details) } catch { /* not worth failing over */ }
}

app.on('second-instance', () => showLauncher())

app.whenReady().then(() => {
  if (process.platform === 'win32') app.setAppUserModelId(APP_ID)
  ensureSourceShortcut()
  settings = loadSettings()
  appSecrets = new SecretFile(dataFile('secrets.json'))
  procs = new ProcessManager({ dataRoot: dataRoot(), onChange: () => warmup.pump(), stateFile: dataFile('running.json'), dotnet: bundledDotnet(), devAllowed: !INSTALLED })
  warmup = new WarmUp({
    getApps: () => apps,
    stateOf: slug => combined({ backend: procs.state(slug, 'be'), frontend: procs.state(slug, 'fe') }),
    start: warmStart,
    prepare: a => procs.prepare(a),
    onChange: () => emit({ type: 'apps' }),
  })
  localClaude = new LocalClaude({ findBin: findClaude, workDir: dataFile('local-claude') })
  mcp = new McpHub({ getServers: () => settings.mcp.servers })
  exposed = new ExposedServer({ hub: mcp, getConfig: () => settings.mcp.expose, ownTools: ATRIUM_TOOLS, getPdfServer: pdfMcpServer })
  remote = new RemoteServer({
    api: { call, subscribe: fn => { listeners.add(fn); return () => listeners.delete(fn) } },
    // Each app on the phone: its own port, forwarding to wherever its screens are served right now.
    getApps: () => apps.filter(a => a.frontend || a.published).map(a => ({
      slug: a.slug, phonePort: a.fePort + PHONE_PORT_OFFSET,
      target: () => uiPort(apps.find(x => x.slug === a.slug) || a),
    })),
    dataDir: app.getPath('userData'),
    secrets: appSecrets,
    onChange: () => { if (win && !win.isDestroyed()) win.webContents.send('launcher:event', { type: 'phone' }) },
  })
  tray = new LauncherTray({
    getApps: () => apps.map(appView),
    alwaysOn: () => alwaysOn(),
    actions: {
      show: showLauncher,
      open: (slug, where) => (where === 'browser' ? call('open', [slug, where]) : call('launch', [slug])).catch(err => notifyError(err)),
      start: slug => call('launch', [slug]).catch(err => notifyError(err)),
      restart: slug => call('restart', [slug]).catch(err => notifyError(err)),
      stop: slug => call('stop', [slug]).catch(() => {}),
      stopAll: () => call('stopAll', []).catch(() => {}),
      quit: () => app.quit(),
    },
  })
  // Installed: set up any app this version ships new or changed (first run, after an update).
  try {
    const { failed } = prepareApps()
    for (const f of failed) console.error(`Couldn't set up ${f.slug}: ${f.error}`)
  } catch (err) { console.error('Setting up apps failed:', err) }
  apps = loadApps()
  setupAppSession()
  const icon = bundledIcon()
  if (icon) applyIcon(icon)

  ipcMain.handle('launcher:call', async (_e, method, args) => {
    try { return { ok: true, result: await call(method, args || [], { remote: false }) } }
    catch (err) { return { ok: false, error: err.message } }
  })

  setInterval(() => { procs.refresh(apps).catch(() => {}); if (warmup.active) warmup.pump() }, 1500)
  Menu.setApplicationMenu(null)
  createWindow()
  applyLoginItem()
  // Find Claude on this computer before any app starts, so they all get it.
  // (An app opened in that first moment switches over once Claude is found.)
  // Also first: stop anything a previous Atrium that crashed left running.
  const envAtStart = JSON.stringify(aiEnv())
  Promise.all([localClaude.start(), localClaude.detect(), mcp.startGateway(), procs.reapLeftovers().catch(() => [])]).catch(() => {}).finally(() => {
    if (JSON.stringify(aiEnv()) !== envAtStart) restartServices()
    watchLocalModelsChoice()
    beginWarmUp()
    applyExpose()
    writeKnowledgeConfig()
  })
})

function notifyError(err) {
  if (Notification.isSupported()) new Notification({ title: 'Atrium', body: err.message, ...withIcon() }).show()
}

app.on('before-quit', async e => {
  if (quitting) return
  e.preventDefault()
  quitting = true
  warmup?.cancel()
  for (const w of appWindows.values()) if (!w.isDestroyed()) w.destroy()
  localClaude?.stop()
  mcp?.close().catch(() => {})
  exposed?.stop().catch(() => {})
  await Promise.allSettled([procs?.stopAll(), remote?.stop()])
  // Anything that didn't go in time (or a part restarted after a crash
  // meanwhile) is killed synchronously before the launcher exits.
  procs?.killAllSync()
  tray?.destroy()
  app.quit()
})
// Last line of defence: never leave an app's process tree behind, however the
// launcher ends (an uncaught error, process.exit).
process.on('exit', () => { try { procs?.killAllSync() } catch { /* exiting */ } })
// With the tray keeping it alive, closing the last window doesn't quit; the
// close handler above decides. Without anything to keep alive, quit.
app.on('window-all-closed', () => { if (!keepAlive() || !tray?.tray || !settings.desktop.closeToTray) app.quit() })
