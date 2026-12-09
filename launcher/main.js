// Atrium (the App Launcher) — Electron main process.
//
// One API (`call`) serves both the desktop window (over IPC) and phones (over
// remote.js). Anything that arrives from a phone is marked remote and gets the
// stricter rules: Claude stays read-only unless edits from the phone are
// allowed on the desktop, and only the desktop can turn phone access on/off.
//
// Desktop extras live here too: the tray (tray.js), apps opened as tabs inside
// the launcher window (or, on request, in a window of their own), notifications when an app is ready or fails, and the window's size
// and position remembered between runs.
//
// Warm-up (warmup.js): as soon as the launcher opens, every app is got ready
// in the background, so Open is instant rather than a wait.
const { app, BrowserWindow, WebContentsView, ipcMain, shell, Menu, Notification, nativeImage, session } = require('electron')
const { execFile } = require('child_process')
const path = require('path')
const fs = require('fs')
const { loadApps, REPO } = require('./apps')
const { ProcessManager } = require('./processes')
const { ClaudeBridge, PERMISSION_MODES, findClaude } = require('./claude')
const { LocalClaude } = require('./local-claude')
const { RemoteServer } = require('./remote')
const { LauncherTray } = require('./tray')
const { WarmUp } = require('./warmup')

// The app is called Atrium, but its data (settings, every app's database)
// stays in the folder it has always used, so renaming loses nothing.
app.setPath('userData', path.join(app.getPath('appData'), 'App Launcher'))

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
  phone: { allowEdits: false },
  desktop: { notify: true, closeToTray: true, warmUp: true, openAtLogin: false },
  pins: [],
  recent: [], // slugs, most recently opened first — warm-up does these early
}
function loadSettings() {
  try {
    const saved = JSON.parse(fs.readFileSync(dataFile('settings.json'), 'utf8'))
    // Older settings files lack newer fields (e.g. Ollama, pins); fill them from the defaults.
    return {
      ...DEFAULT_SETTINGS, ...saved,
      ai: { ...DEFAULT_SETTINGS.ai, ...(saved.ai || {}) },
      phone: { ...DEFAULT_SETTINGS.phone, ...(saved.phone || {}) },
      desktop: { ...DEFAULT_SETTINGS.desktop, ...(saved.desktop || {}) },
      pins: Array.isArray(saved.pins) ? saved.pins.filter(s => typeof s === 'string') : [],
      recent: Array.isArray(saved.recent) ? saved.recent.filter(s => typeof s === 'string').slice(0, 50) : [],
    }
  } catch { return structuredClone(DEFAULT_SETTINGS) }
}
function saveSettings(s) {
  fs.mkdirSync(path.dirname(dataFile('settings.json')), { recursive: true })
  fs.writeFileSync(dataFile('settings.json'), JSON.stringify(s, null, 2), { mode: 0o600 })
}
let settings = null

// "Claude on this computer" (local-claude.js): used when chosen, and also when
// Claude is the choice but no Claude key was given — so a computer with Claude
// Code signed in needs no setup at all.
function useLocalClaude() {
  const a = settings.ai
  if (!localClaude?.ready) return false
  return a.preferred === 'ClaudeLocal' || (a.preferred === 'Claude' && !a.anthropicKey)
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
  if (a.ollamaEnabled) { env.Ollama__Enabled = 'true'; set('Ollama__BaseUrl', a.ollamaUrl); set('Ollama__Model', a.ollamaModel) }
  return env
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
let procs, claude, remote, tray, warmup, localClaude

function appView(a) {
  return {
    slug: a.slug, title: a.title, blurb: a.blurb, icon: a.icon, fePort: a.fePort, bePort: a.bePort,
    palette: a.palette, exists: a.exists, ready: !!(a.backend && a.frontend), installed: a.installed,
    url: appUrl(a), pinned: settings.pins.includes(a.slug),
    backend: procs.state(a.slug, 'be'), frontend: procs.state(a.slug, 'fe'),
    opening: pendingOpen.has(a.slug), problem: problemFor(a),
    warming: warmup.isWarming(a.slug), queued: warmup.isQueued(a.slug),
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
  { test: /still in use and could not be freed/i,
    text: 'Another program is holding on to what this app needs, so it couldn’t start. Press Try again — Atrium will clear it.' },
  { test: /NETSDK1045|does not support targeting \.NET 8|requires \.NET/i,
    text: 'This app needs a .NET version this computer doesn’t have yet.', fix: { label: 'Download .NET 8', url: 'https://dotnet.microsoft.com/download/dotnet/8.0' } },
]
function problemFor(a) {
  const be = procs.state(a.slug, 'be'), fe = procs.state(a.slug, 'fe')
  const err = startErrors.get(a.slug)
  if (!err && be !== 'failed' && fe !== 'failed') return null
  const text = [err || '', ...procs.log(a.slug, 'be').slice(-60), ...procs.log(a.slug, 'fe').slice(-60)].join('\n')
  const known = PROBLEMS.find(p => p.test.test(text))
  return known ? { text: known.text, fix: known.fix || null } : { text: 'The app stopped unexpectedly. Try again — if it keeps happening, copy the details and send them to whoever set this up.', fix: null }
}

function launch(a, { open = true } = {}) {
  if (!a.backend || !a.frontend) throw new Error('This app’s files are missing from this computer.')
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
  startErrors.delete(a.slug)
  procs.start(a, aiEnv()).catch(err => {
    pendingOpen.delete(a.slug)
    tellWhenReady.delete(a.slug)
    startErrors.set(a.slug, err.message)
    emit({ type: 'apps' })
    notifyProblem(a)
  })
  emit({ type: 'apps' })
}

// A warm-up start: quiet (no notifications), and it never takes ports from
// another program. Resolves once the app's processes are up and booting.
function warmStart(a) {
  startErrors.delete(a.slug)
  return procs.start(a, aiEnv(), { takePorts: false }).catch(err => {
    if (err.code !== 'PORT_BUSY') startErrors.set(a.slug, err.message)
    emit({ type: 'apps' })
    throw err
  })
}

// Apps are kept ready all the time while "get every app ready" is on: Close
// restarts them, and one that crashes is started again (a few times at most,
// so an app that can't run doesn't loop forever).
const alwaysOn = () => !!settings.desktop.warmUp
function quietStart(a) {
  startErrors.delete(a.slug)
  procs.start(a, aiEnv()).catch(err => { startErrors.set(a.slug, err.message); emit({ type: 'apps' }) })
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
  warmup.run([...settings.pins, ...settings.recent.filter(s => !settings.pins.includes(s))])
}

// New AI keys reach running apps by restarting only their service; their
// screens, and any window showing them, stay put.
// Runs in the background, a few at a time; returns how many it's restarting.
function restartServices() {
  const queue = apps.filter(a => procs.state(a.slug, 'be') === 'running')
  const worker = async () => { for (let a; (a = queue.shift());) await procs.restartBackend(a, aiEnv()).catch(() => {}) }
  const count = queue.length
  for (let i = 0; i < Math.min(4, count); i++) worker()
  return count
}

// Open the launcher when the person signs in, straight to the tray.
function applyLoginItem() {
  if (!['win32', 'darwin'].includes(process.platform)) return
  const args = app.isPackaged ? ['--hidden'] : [app.getAppPath(), '--hidden']
  app.setLoginItemSettings({ openAtLogin: !!settings.desktop.openAtLogin, path: process.execPath, args })
}

// What the apps need on this computer: the .NET 10 SDK (builds every app's
// service; PDF Services runs on it), the .NET 8 runtime (most services run on
// it), and Node.js (the screens). Checked once and on "Check again".
let requirementsCache = null
function requirements(force = false) {
  if (requirementsCache && !force) return requirementsCache
  const run = (cmd, args) => new Promise(resolve =>
    execFile(cmd, args, { windowsHide: true, timeout: 15000, shell: process.platform === 'win32' && cmd === 'npm' }, (err, out) => resolve(err ? null : String(out))))
  requirementsCache = Promise.all([run('dotnet', ['--list-sdks']), run('dotnet', ['--list-runtimes']), run('node', ['--version']), run('npm', ['--version'])]).then(([sdks, runtimes, node, npm]) => {
    const majors = String(sdks || '').split(/\r?\n/).map(l => Number((l.match(/^(\d+)\./) || [])[1])).filter(Boolean)
    const missing = []
    if (!majors.some(m => m >= 10)) missing.push({ name: majors.length ? '.NET 10 SDK (this computer has an older one)' : 'Microsoft .NET 10 SDK', url: 'https://dotnet.microsoft.com/download/dotnet/10.0' })
    if (!/Microsoft\.AspNetCore\.App 8\./.test(String(runtimes || ''))) missing.push({ name: '.NET 8 runtime (ASP.NET Core)', url: 'https://dotnet.microsoft.com/download/dotnet/8.0' })
    if (!node || !npm) missing.push({ name: 'Node.js', url: 'https://nodejs.org/en/download' })
    return { ok: missing.length === 0, missing }
  })
  return requirementsCache
}
const appUrl = a => `http://localhost:${a.fePort}${a.homePath || '/'}`
const appOrigin = a => `http://localhost:${a.fePort}`

const find = slug => {
  const a = apps.find(x => x.slug === slug)
  if (!a) throw new Error('Unknown app')
  return a
}

// Claude may only work inside one app folder or the repo root.
function claudeFolder(slug) {
  if (!slug || slug === '__repo__') return REPO
  return find(slug).dir
}

// ── Apps in their own windows ──────────────────────────────────────────────
// Each app opens in a plain, sandboxed window with no bridge to Node. It may
// only navigate within its own localhost origin; any other link goes to the
// browser. Camera and microphone are granted to the apps' own origins only
// (the snap tools take photos; Book Reader and Meeting Manager use audio).
const APP_PARTITION = 'persist:apps'
const ALLOWED_PERMISSIONS = new Set(['media', 'clipboard-sanitized-write', 'notifications', 'fullscreen'])
const isAppOrigin = url => {
  try {
    const u = new URL(url)
    return u.protocol === 'http:' && u.hostname === 'localhost' && apps.some(a => String(a.fePort) === u.port)
  } catch { return false }
}

function setupAppSession() {
  const ses = session.fromPartition(APP_PARTITION)
  ses.setPermissionRequestHandler((wc, permission, done, details) =>
    done(ALLOWED_PERMISSIONS.has(permission) && isAppOrigin(details.requestingUrl || wc.getURL())))
  ses.setPermissionCheckHandler((wc, permission, origin) => ALLOWED_PERMISSIONS.has(permission) && isAppOrigin(origin))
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
    webPreferences: { partition: APP_PARTITION, contextIsolation: true, nodeIntegration: false, sandbox: true },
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
      return a ? { slug, title: a.title, icon: a.icon, palette: a.palette, loading: !tabs.get(slug).view } : null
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
    webPreferences: { partition: APP_PARTITION, contextIsolation: true, nodeIntegration: false, sandbox: true },
  })
  view.setBackgroundColor('#ffffff')
  makeAppContents(a, view.webContents, title => { if (activeTab === a.slug && win && !win.isDestroyed()) win.setTitle(title) })
  view.webContents.loadURL(appUrl(a))
  t.view = view
  pendingOpen.delete(a.slug)
}

function layoutTabs() {
  if (!win || win.isDestroyed()) return
  for (const [slug, t] of tabs) {
    if (!t.view) continue
    const show = slug === activeTab && stageBounds && win.isVisible()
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

async function call(method, args, { remote: fromPhone = false } = {}) {
  switch (method) {
    case 'apps': return apps.map(appView)
    // The one button: start if needed, then open when ready. From a phone it
    // only starts (apps open on the computer).
    case 'launch': launch(find(args[0]), { open: !fromPhone }); return appView(find(args[0]))
    case 'requirements': return requirements(!!args[0])
    case 'start': {
      const a = find(args[0])
      warmup.forget(a.slug); tellWhenReady.add(a.slug)
      await procs.start(a, aiEnv())
      return appView(a)
    }
    case 'restart': {
      const a = find(args[0])
      warmup.forget(a.slug); tellWhenReady.add(a.slug)
      startErrors.delete(a.slug)
      await procs.restart(a, aiEnv())
      return appView(a)
    }
    // Close: the app's tab and window close and it stops. With "get every app
    // ready" on, apps are always kept ready, so it then starts again, fresh.
    case 'stop': {
      const a = find(args[0])
      warmup.forget(a.slug); pendingOpen.delete(a.slug); tellWhenReady.delete(a.slug); startErrors.delete(a.slug)
      closeAppWindow(a.slug); closeTab(a.slug); await procs.stop(a.slug)
      if (alwaysOn()) quietStart(a)
      return appView(a)
    }
    case 'stopAll': {
      pendingOpen.clear(); tellWhenReady.clear(); startErrors.clear()
      for (const slug of appWindows.keys()) closeAppWindow(slug)
      for (const slug of [...tabs.keys()]) closeTab(slug)
      warmup.cancel()
      await procs.stopAll()
      if (alwaysOn()) { warmup.done.clear(); beginWarmUp() }
      return true
    }
    case 'warmup': return { ...warmup.status(), alwaysOn: alwaysOn() }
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

    case 'claudeStatus': return { ...(await claude.status()), phoneAllowEdits: settings.phone.allowEdits }
    case 'claudeNew': return claude.newConversation()
    case 'claudeSend': {
      const [id, opts] = args
      let mode = PERMISSION_MODES.includes(opts?.permissionMode) ? opts.permissionMode : 'plan'
      if (fromPhone && !settings.phone.allowEdits) mode = 'plan'
      await claude.send(id, { message: opts?.message, cwd: claudeFolder(opts?.app), permissionMode: mode, model: opts?.model })
      return { mode }
    }
    case 'claudeStop': claude.stop(args[0]); return true
    case 'claudeReset': claude.reset(args[0]); return true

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
      if (next.phone && typeof next.phone.allowEdits === 'boolean') settings.phone.allowEdits = next.phone.allowEdits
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

    case 'ollamaStatus': if (fromPhone) throw new Error('Check Ollama on the computer.'); return ollamaStatus(args[0])

    case 'phoneStatus': return remote.status()
    case 'phoneStart': if (fromPhone) throw new Error('Only the computer can do that.'); { const s = await remote.start(); tray?.update(); return s }
    case 'phoneStop': if (fromPhone) throw new Error('Only the computer can do that.'); { const s = await remote.stop(); tray?.update(); return s }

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
function bundledIcon() {
  try {
    const img = nativeImage.createFromPath(path.join(__dirname, 'renderer', 'assets', 'atrium-icon.png'))
    return img.isEmpty() ? null : img
  } catch { return null }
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
    title: 'Atrium', backgroundColor: '#fff8f3', show: false,
    ...withIcon(),
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, nodeIntegration: false, sandbox: true },
  })
  if (saved?.maximized) win.maximize()
  if (process.platform === 'win32') {
    win.setAppDetails({
      appId: 'local.standalone-launcher',
      // Installed, the icon is built into Atrium.exe (Windows can't read one
      // from inside the app archive); from source it's the .ico in assets.
      appIconPath: app.isPackaged ? process.execPath : path.join(__dirname, 'renderer', 'assets', 'atrium.ico'),
      appIconIndex: 0,
      relaunchCommand: app.isPackaged ? `"${process.execPath}"` : `"${process.execPath}" "${__dirname}"`,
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

app.on('second-instance', () => showLauncher())

app.whenReady().then(() => {
  if (process.platform === 'win32') app.setAppUserModelId('local.standalone-launcher')
  settings = loadSettings()
  procs = new ProcessManager({ dataRoot: path.join(app.getPath('userData'), 'app-data'), onChange: () => warmup.pump() })
  warmup = new WarmUp({
    getApps: () => apps,
    stateOf: slug => combined({ backend: procs.state(slug, 'be'), frontend: procs.state(slug, 'fe') }),
    start: warmStart,
    prepare: a => procs.prepare(a),
    onChange: () => emit({ type: 'apps' }),
  })
  claude = new ClaudeBridge({ onEvent: (id, ev) => emit({ type: 'claude', id, ev }) })
  localClaude = new LocalClaude({ findBin: findClaude, workDir: dataFile('local-claude') })
  remote = new RemoteServer({
    api: { call, subscribe: fn => { listeners.add(fn); return () => listeners.delete(fn) } },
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
  const envAtStart = JSON.stringify(aiEnv())
  Promise.all([localClaude.start(), localClaude.detect()]).catch(() => {}).finally(() => {
    if (JSON.stringify(aiEnv()) !== envAtStart) restartServices()
    beginWarmUp()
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
  claude?.stopAll()
  for (const w of appWindows.values()) if (!w.isDestroyed()) w.destroy()
  localClaude?.stop()
  await Promise.allSettled([procs?.stopAll(), remote?.stop()])
  tray?.destroy()
  app.quit()
})
// With the tray keeping it alive, closing the last window doesn't quit; the
// close handler above decides. Without anything to keep alive, quit.
app.on('window-all-closed', () => { if (!keepAlive() || !tray?.tray || !settings.desktop.closeToTray) app.quit() })
