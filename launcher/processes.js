// Starts and stops each app's backend (dotnet run) and frontend (vite).
//
// • Local mode is on for everything started here: no sign-in, and the app's own
//   code refuses anything but localhost (see each app's Middleware/LocalMode.cs).
// • Each backend gets its own data folder under the launcher's userData, so the
//   launcher never touches a database you made by hand.
// • Logs are kept in memory (last 400 lines per process) for the log viewer.
// • Stop kills the whole process tree. On Windows `npm`/`dotnet` spawn children
//   that outlive their parent, which then keep holding the port — taskkill /T
//   is what actually frees it.
// • Start is always a fresh start: it stops the app's previous run and anything
//   else listening on that app's own two ports, then starts new ones. It never
//   touches any other port. Warm-up starts pass `takePorts: false`: they skip an
//   app whose ports are taken rather than stop someone else's program.
// • prepare() does the slow one-time work (npm install, first .NET build)
//   without starting anything, so a later start is quick.
const { spawn, execFile } = require('child_process')
const fs = require('fs')
const net = require('net')
const path = require('path')

const MAX_LOG = 400
const isWin = process.platform === 'win32'

class ProcessManager {
  constructor({ dataRoot, onChange }) {
    this.dataRoot = dataRoot
    this.onChange = onChange
    this.procs = new Map() // key `${slug}:be|fe` -> { child, log: [], state }
    this.preparing = new Map() // slug -> promise of the one-time setup in progress
    this.starting = new Map()  // slug -> promise of the start in progress
  }

  key(slug, part) { return `${slug}:${part}` }

  log(slug, part) {
    return this.procs.get(this.key(slug, part))?.log || []
  }

  state(slug, part) {
    return this.procs.get(this.key(slug, part))?.state || 'stopped'
  }

  push(entry, line) {
    for (const l of String(line).split(/\r?\n/)) {
      if (!l.trim()) continue
      entry.log.push(l)
      if (entry.log.length > MAX_LOG) entry.log.shift()
    }
  }

  spawnPart(app, part, env) {
    const k = this.key(app.slug, part)
    if (this.procs.get(k)?.child) return
    let cmd, args, cwd
    if (part === 'be') {
      const dataDir = path.join(this.dataRoot, app.slug)
      fs.mkdirSync(dataDir, { recursive: true })
      moveLegacyFiles(app.backend.dir, dataDir)
      cmd = 'dotnet'
      args = ['run', '--no-launch-profile', '--project', app.backend.csproj]
      cwd = app.backend.dir
      env = {
        ...env,
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: `http://localhost:${app.bePort}`,
        LocalMode__Enabled: 'true',
        // Where the app keeps the files it saves (uploads, videos, keys): next to its database.
        APP_DATA_DIR: dataDir,
        ConnectionStrings__DefaultConnection: `Data Source=${path.join(dataDir, 'app.db')}`,
      }
    } else {
      // Windows can't spawn npm.cmd directly; run it through cmd.exe with a fixed
      // command line (nothing user-supplied goes into it).
      cmd = isWin ? 'cmd.exe' : 'npm'
      args = isWin ? ['/d', '/s', '/c', 'npm run dev'] : ['run', 'dev']
      cwd = app.frontend
    }
    // Keep what came before this run (e.g. "freed port …") at the top of the log.
    const prior = this.procs.get(k)?.log || []
    const entry = { child: null, log: prior.slice(-50), state: 'starting' }
    this.procs.set(k, entry)
    this.push(entry, `$ ${cmd} ${args.join(' ')}`)
    const child = spawn(cmd, args, { cwd, env: { ...process.env, ...env }, windowsHide: true })
    entry.child = child
    child.stdout.on('data', d => { this.push(entry, d); this.onChange() })
    child.stderr.on('data', d => { this.push(entry, d); this.onChange() })
    child.on('error', err => { this.push(entry, `failed to start: ${err.message}`); entry.state = 'failed'; entry.child = null; this.onChange() })
    child.on('exit', code => {
      this.push(entry, `exited (${code})`)
      entry.state = code === 0 || entry.stopping ? 'stopped' : 'failed'
      entry.child = null
      this.onChange()
    })
    this.onChange()
  }

  /** Start (or restart) an app. Only one start runs per app at a time: a
   *  second request while one is underway (a click during warm-up, Close then
   *  Try again) joins it instead of fighting it for the app's ports. */
  start(app, aiEnv, opts = {}) {
    const running = this.starting.get(app.slug)
    if (running) return running
    const job = this.startNow(app, aiEnv, opts).finally(() => this.starting.delete(app.slug))
    this.starting.set(app.slug, job)
    return job
  }

  async startNow(app, aiEnv, { takePorts = true } = {}) {
    if (!app.backend || !app.frontend) throw new Error(`${app.title} is missing its backend or frontend folder`)
    // Setup already underway (warm-up)? Let it finish rather than run it twice.
    await this.preparing.get(app.slug)?.catch(() => {})
    if (!takePorts) {
      for (const port of [app.bePort, app.fePort]) {
        // Someone else's program on the app's port is left alone. A leftover copy
        // of this same app (from a crash, or a launcher that was killed) is not
        // someone else's: it's taken over below like any fresh start.
        if (this.procs.get(this.key(app.slug, port === app.bePort ? 'be' : 'fe'))?.child || !await portInUse(port)) continue
        const holders = await listeners(port)
        // The app's folder followed by a separator, so "cosmos" doesn't match "cosmos-2".
        const dirs = [path.sep, '/'].map(sep => String(app.dir).toLowerCase() + sep)
        if (holders.length && holders.every(p => p.cmd && dirs.some(d => p.cmd.toLowerCase().includes(d)))) continue
        const err = new Error(`Port ${port} is in use by another program.`)
        err.code = 'PORT_BUSY'
        throw err
      }
    }
    // Always a fresh start: stop our own copy, then free the app's two ports from
    // anything else still holding them (an old dev server, a crashed run).
    await this.stop(app.slug)
    for (const port of [app.bePort, app.fePort]) {
      const freed = await freePort(port)
      if (freed.length) {
        const entry = this.procs.get(this.key(app.slug, port === app.bePort ? 'be' : 'fe')) || { log: [] }
        this.procs.set(this.key(app.slug, port === app.bePort ? 'be' : 'fe'), { ...entry, child: null, state: 'stopped' })
        this.push(this.procs.get(this.key(app.slug, port === app.bePort ? 'be' : 'fe')),
          `freed port ${port}: stopped ${freed.map(p => `${p.name} (pid ${p.pid})`).join(', ')}`)
      }
      if (await portInUse(port)) {
        // A second, harder round: whatever holds it now (a process can take a
        // few seconds to let go after it's told to stop).
        const again = await freePort(port, 10000)
        if (await portInUse(port)) {
          const who = [...new Set(again.map(p => p.name.replace(/\.exe$/i, '')))].join(', ')
          throw new Error(`Port ${port} is still in use and could not be freed${who ? ` (held by ${who})` : ''}.`)
        }
      }
    }
    if (!app.installed) await this.npmInstall(app)
    this.spawnPart(app, 'be', aiEnv)
    this.spawnPart(app, 'fe', {})
  }

  async restart(app, aiEnv) {
    return this.start(app, aiEnv)
  }

  /** Restart only the app's service, e.g. so it picks up new AI keys. Its
   *  screens (and any window showing them) stay as they are. */
  async restartBackend(app, aiEnv) {
    const k = this.key(app.slug, 'be')
    const entry = this.procs.get(k)
    if (!entry?.child) return false
    const exited = new Promise(resolve => entry.child.once('exit', resolve))
    await this.kill(k)
    await Promise.race([exited, new Promise(r => setTimeout(r, 5000))])
    for (let i = 0; i < 20 && await portInUse(app.bePort); i++) await new Promise(r => setTimeout(r, 250))
    this.spawnPart(app, 'be', aiEnv)
    return true
  }

  /** One-time setup without starting: install the screens' packages and build
   *  the service. Safe to call more than once; it only does what's missing. */
  prepare(app) {
    if (this.preparing.has(app.slug)) return this.preparing.get(app.slug)
    const job = (async () => {
      if (!app.backend || !app.frontend) return
      if (!app.installed) await this.npmInstall(app)
      if (!fs.existsSync(path.join(app.backend.dir, 'bin', 'Debug'))) await this.dotnetBuild(app)
    })().finally(() => { this.preparing.delete(app.slug); this.onChange() })
    this.preparing.set(app.slug, job)
    return job
  }

  dotnetBuild(app) {
    return new Promise((resolve, reject) => {
      const k = this.key(app.slug, 'be')
      const entry = { child: null, log: this.procs.get(k)?.log?.slice(-50) || [], state: 'installing' }
      this.procs.set(k, entry)
      this.push(entry, '$ dotnet build (first run)')
      this.onChange()
      const child = spawn('dotnet', ['build', app.backend.csproj, '-nologo', '-v', 'q'], { cwd: app.backend.dir, windowsHide: true })
      child.stdout.on('data', d => this.push(entry, d))
      child.stderr.on('data', d => this.push(entry, d))
      child.on('error', err => { this.push(entry, `failed to start: ${err.message}`); entry.state = 'failed'; this.onChange(); reject(err) })
      child.on('exit', code => {
        if (code === 0) { entry.state = 'stopped'; this.onChange(); resolve() }
        else { this.push(entry, `dotnet build failed (${code})`); entry.state = 'failed'; this.onChange(); reject(new Error(`dotnet build failed (${code})`)) }
      })
    })
  }

  npmInstall(app) {
    return new Promise((resolve, reject) => {
      const k = this.key(app.slug, 'fe')
      const entry = { child: null, log: this.procs.get(k)?.log?.slice(-50) || [], state: 'installing' }
      this.procs.set(k, entry)
      this.push(entry, '$ npm install (first run)')
      this.onChange()
      const child = isWin
        ? spawn('cmd.exe', ['/d', '/s', '/c', 'npm install --no-audit --no-fund'], { cwd: app.frontend, windowsHide: true })
        : spawn('npm', ['install', '--no-audit', '--no-fund'], { cwd: app.frontend })
      child.stdout.on('data', d => this.push(entry, d))
      child.stderr.on('data', d => this.push(entry, d))
      child.on('error', err => { this.push(entry, `failed to start: ${err.message}`); entry.state = 'failed'; this.onChange(); reject(err) })
      child.on('exit', code => {
        if (code === 0) { entry.state = 'stopped'; app.installed = true; this.onChange(); resolve() }
        else { this.push(entry, `npm install failed (${code})`); entry.state = 'failed'; this.onChange(); reject(new Error(`npm install failed (${code})`)) }
      })
    })
  }

  async stop(slug) {
    await Promise.all(['fe', 'be'].map(part => this.kill(this.key(slug, part))))
  }

  kill(k) {
    const entry = this.procs.get(k)
    if (!entry?.child) return Promise.resolve()
    entry.stopping = true
    const pid = entry.child.pid
    return new Promise(resolve => {
      if (isWin) execFile('taskkill', ['/PID', String(pid), '/T', '/F'], () => resolve())
      else { try { process.kill(-pid, 'SIGTERM') } catch { entry.child.kill('SIGTERM') } resolve() }
    })
  }

  async stopAll() {
    await Promise.all([...this.procs.keys()].map(k => this.kill(k)))
  }

  /** Mark parts "running" once their port answers. Called on a timer. */
  async refresh(apps) {
    let changed = false
    await Promise.all(apps.flatMap(app => [['be', app.bePort], ['fe', app.fePort]].map(async ([part, port]) => {
      const entry = this.procs.get(this.key(app.slug, part))
      if (!entry?.child) return
      const up = await portInUse(port)
      const next = up ? 'running' : 'starting'
      if (entry.state !== next) { entry.state = next; changed = true }
    })))
    if (changed) this.onChange()
  }
}

// Files apps used to save in their program folder, moved (once) into the
// app's data folder: there they survive updates and "Clear data" reaches them.
const LEGACY_FILES = ['uploads', 'videos', 'secrets-master.key', 'emmd-seal-key.pem']
function moveLegacyFiles(programDir, dataDir) {
  for (const name of LEGACY_FILES) {
    const from = path.join(programDir, name), to = path.join(dataDir, name)
    if (!fs.existsSync(from) || fs.existsSync(to)) continue
    try { fs.renameSync(from, to) } catch {
      try { fs.cpSync(from, to, { recursive: true }); fs.rmSync(from, { recursive: true, force: true }) } catch { /* left where it was */ }
    }
  }
}

/** True when something is listening on localhost:port — IPv4 or IPv6
 *  (Vite binds "localhost", which is ::1 on current Node/Windows). */
async function portInUse(port) {
  const one = host => new Promise(resolve => {
    const sock = net.connect({ host, port })
    sock.setTimeout(600)
    sock.once('connect', () => { sock.destroy(); resolve(true) })
    sock.once('timeout', () => { sock.destroy(); resolve(false) })
    sock.once('error', () => resolve(false))
  })
  const [v4, v6] = await Promise.all([one('127.0.0.1'), one('::1')])
  return v4 || v6
}

/** Processes listening on a local TCP port: pid, name and command line (so a
 *  leftover copy of one of our apps can be told apart from someone else's program). */
function listeners(port) {
  return new Promise(resolve => {
    if (isWin) {
      execFile('powershell', ['-NoProfile', '-NonInteractive', '-Command',
        `Get-NetTCPConnection -LocalPort ${Number(port)} -State Listen -ErrorAction SilentlyContinue | ` +
        `Select-Object -ExpandProperty OwningProcess -Unique | ForEach-Object { $p = Get-CimInstance Win32_Process -Filter "ProcessId=$_" -ErrorAction SilentlyContinue; "$_|$($p.Name)|$($p.CommandLine)" }`],
        { windowsHide: true, timeout: 15000 }, (err, out) => {
          resolve(String(out || '').split(/\r?\n/).map(l => l.trim()).filter(Boolean)
            .map(l => { const [pid, name, ...cmd] = l.split('|'); return { pid: Number(pid), name: name || 'unknown', cmd: cmd.join('|') } })
            .filter(p => p.pid > 4 && p.pid !== process.pid))
        })
    } else {
      execFile('lsof', ['-nP', `-iTCP:${Number(port)}`, '-sTCP:LISTEN', '-Fpc'], (err, out) => {
        const res = []; let cur = null
        for (const l of String(out || '').split('\n')) {
          if (l.startsWith('p')) { cur = { pid: Number(l.slice(1)), name: 'unknown' }; res.push(cur) }
          else if (l.startsWith('c') && cur) cur.name = l.slice(1)
        }
        Promise.all(res.filter(p => p.pid !== process.pid).map(p => new Promise(done =>
          execFile('ps', ['-o', 'command=', '-p', String(p.pid)], (e, o) => done({ ...p, cmd: String(o || '').trim() })))))
          .then(resolve)
      })
    }
  })
}

/** Stop whatever listens on this port (with its child processes). Returns what was stopped. */
async function freePort(port, waitMs = 5000) {
  const found = await listeners(port)
  await Promise.all(found.map(p => new Promise(resolve => {
    if (isWin) execFile('taskkill', ['/PID', String(p.pid), '/T', '/F'], { windowsHide: true }, () => resolve())
    else { try { process.kill(p.pid, 'SIGTERM') } catch { /* gone */ } resolve() }
  })))
  for (let i = 0; i < waitMs / 250 && found.length && await portInUse(port); i++) await new Promise(r => setTimeout(r, 250))
  return found
}

module.exports = { ProcessManager, portInUse, freePort }
