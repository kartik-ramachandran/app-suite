// Starts and stops each app.
//
// Two ways to run an app, chosen per app (apps.js decides, the UI shows it):
//   • published — a Release build made by scripts/build-apps.mjs: ONE process,
//     `dotnet <App>.dll`, serving both the API and the built screens (wwwroot)
//     on the app's service port. Production environment, no dev toolchain.
//   • dev — the source tree: `dotnet run` (Development) for the service and the
//     Vite dev server for the screens. Used when there is no published build.
//
// • Local mode is on for everything started here: no sign-in, and the app's own
//   code refuses anything that isn't this computer (Middleware/LocalMode.cs).
// • Each backend gets its own data folder under the launcher's userData, so the
//   launcher never touches a database you made by hand.
// • Logs are kept in memory (last 400 lines per process) for the log viewer.
// • Stop kills the whole process tree of what THIS launcher started — nothing
//   else. On Windows that is `taskkill /T` on the PID we spawned; elsewhere the
//   child is spawned as its own process group and the group is signalled.
// • Ports: a start never kills someone else's program. If the app's port is
//   held by a leftover copy of this same app (its command line lies in the
//   app's folder or its published build — e.g. after a crash), that copy is
//   stopped; any other program makes the start fail with PORT_BUSY, naming it,
//   and the desktop UI offers an explicit "Stop it" (main.js: freePort).
// • The PIDs started are written to a small state file, so leftovers from a
//   launcher that crashed are cleaned up on the next launch (reapLeftovers).
const { spawn, execFile, execFileSync } = require('child_process')
const fs = require('fs')
const net = require('net')
const path = require('path')

const MAX_LOG = 400
const isWin = process.platform === 'win32'

class ProcessManager {
  /**
   * @param {object} o
   * @param {string} o.dataRoot      where each app's data folder lives
   * @param {() => void} o.onChange
   * @param {string} [o.stateFile]   where started PIDs are remembered (crash cleanup)
   */
  constructor({ dataRoot, onChange, stateFile, dotnet = null, devAllowed = true }) {
    this.dataRoot = dataRoot
    // The installer's own .NET runtime (null: use the one on PATH), and whether an
    // app may run from source. Installed Atrium never does: its users aren't developers.
    this.dotnet = dotnet
    this.devAllowed = devAllowed
    this.onChange = onChange
    this.stateFile = stateFile || null
    this.procs = new Map() // key `${slug}:be|fe` -> { child, log: [], state }
    this.preparing = new Map() // slug -> promise of the one-time setup in progress
    this.starting = new Map()  // slug -> promise of the start in progress
    this.modes = new Map()     // slug -> 'published' | 'dev' (of the current/last run)
  }

  key(slug, part) { return `${slug}:${part}` }

  /** How an app runs (or would run): a published build when there is one. */
  modeOf(app) { return app.published ? 'published' : this.devAllowed ? 'dev' : 'missing' }

  /** In published mode the screens are served by the service itself: 'fe' mirrors 'be'. */
  partKey(slug, part) {
    return part === 'fe' && this.modes.get(slug) === 'published' ? this.key(slug, 'be') : this.key(slug, part)
  }

  log(slug, part) {
    if (part === 'fe' && this.modes.get(slug) === 'published') return ['(published build: the screens are served by the service — see its log)']
    return this.procs.get(this.key(slug, part))?.log || []
  }

  state(slug, part) {
    return this.procs.get(this.partKey(slug, part))?.state || 'stopped'
  }

  push(entry, line) {
    for (const l of String(line).split(/\r?\n/)) {
      if (!l.trim()) continue
      entry.log.push(l)
      if (entry.log.length > MAX_LOG) entry.log.shift()
    }
  }

  /** The ports a run of this app uses. */
  portsOf(app) {
    return this.modeOf(app) === 'published' ? [app.bePort] : [app.bePort, app.fePort]
  }

  spawnPart(app, part, env) {
    const k = this.key(app.slug, part)
    if (this.procs.get(k)?.child) return
    const published = this.modeOf(app) === 'published'
    let cmd, args, cwd
    if (part === 'be') {
      const dataDir = path.join(this.dataRoot, app.slug)
      fs.mkdirSync(dataDir, { recursive: true })
      if (app.backend) moveLegacyFiles(app.backend.dir, dataDir)
      if (published) {
        cmd = this.dotnet || 'dotnet'
        args = [app.published.dll]
        // The content root (and so wwwroot) is the working directory.
        cwd = app.published.dir
      } else {
        cmd = 'dotnet'
        args = ['run', '--no-launch-profile', '--project', app.backend.csproj]
        cwd = app.backend.dir
      }
      env = {
        ...env,
        ASPNETCORE_ENVIRONMENT: published ? 'Production' : 'Development',
        ASPNETCORE_URLS: `http://localhost:${app.bePort}`,
        LocalMode__Enabled: 'true',
        // Where the app keeps the files it saves (uploads, videos, keys): next to its database.
        APP_DATA_DIR: dataDir,
        ConnectionStrings__DefaultConnection: `Data Source=${path.join(dataDir, 'app.db')}`,
      }
      if (published && this.dotnet) {
        // Only the bundled runtime: never a different one installed on the computer.
        env.DOTNET_ROOT = path.dirname(this.dotnet)
        env.DOTNET_MULTILEVEL_LOOKUP = '0'
      }
      if (!published) {
        // Dev mode: the screens are on the Vite port and reach the service through
        // Vite's proxy, so the browser's Origin is the Vite port. The app's local-mode
        // guard only accepts origins it is told about.
        env.LocalMode__AllowedOrigins__0 = `http://localhost:${app.fePort}`
        env.LocalMode__AllowedOrigins__1 = `http://127.0.0.1:${app.fePort}`
      }
    } else {
      cwd = app.frontend
      // Vite directly (every app's `npm run dev` is plain `vite`): one process we
      // own, whose command line names the app's folder, instead of a cmd.exe/npm
      // wrapper that outlives its child on Windows.
      const vite = path.join(app.frontend, 'node_modules', 'vite', 'bin', 'vite.js')
      if (fs.existsSync(vite)) { cmd = 'node'; args = [vite] }
      else if (isWin) { cmd = 'cmd.exe'; args = ['/d', '/s', '/c', 'npm run dev'] }
      else { cmd = 'npm'; args = ['run', 'dev'] }
    }
    // Keep what came before this run (e.g. "port busy …") at the top of the log.
    const prior = this.procs.get(k)?.log || []
    const entry = { child: null, log: prior.slice(-50), state: 'starting' }
    this.procs.set(k, entry)
    this.push(entry, `$ ${cmd} ${args.join(' ')}${part === 'be' ? `   (${published ? 'published build' : 'dev mode'})` : ''}`)
    // POSIX: its own process group, so stop() can signal the whole tree.
    const child = spawn(cmd, args, { cwd, env: { ...process.env, ...env }, windowsHide: true, detached: !isWin })
    entry.child = child
    if (child.pid) this.remember(child.pid, app, part)
    child.stdout.on('data', d => { this.push(entry, d); this.onChange() })
    child.stderr.on('data', d => { this.push(entry, d); this.onChange() })
    child.on('error', err => { this.push(entry, `failed to start: ${err.message}`); entry.state = 'failed'; entry.child = null; this.onChange() })
    child.on('exit', code => {
      this.push(entry, `exited (${code})`)
      entry.state = code === 0 || entry.stopping ? 'stopped' : 'failed'
      entry.child = null
      if (child.pid) this.forget(child.pid)
      this.onChange()
    })
    this.onChange()
  }

  /** Start (or restart) an app. Only one start runs per app at a time: a
   *  second request while one is underway (a click during warm-up, Close then
   *  Try again) joins it instead of fighting it for the app's ports. */
  start(app, env, opts = {}) {
    const running = this.starting.get(app.slug)
    if (running) return running
    const job = this.startNow(app, env, opts).finally(() => this.starting.delete(app.slug))
    this.starting.set(app.slug, job)
    return job
  }

  /** True while any process this launcher started for the app is alive. */
  isLive(slug) {
    return ['be', 'fe'].some(p => this.procs.get(this.key(slug, p))?.child)
  }

  async startNow(app, env, { onlyIfStopped = false } = {}) {
    if (this.modeOf(app) === 'missing') throw new Error(`${app.title} isn’t included in this copy of Atrium. Reinstall Atrium to get it.`)
    if (this.modeOf(app) === 'dev' && !app.backend) throw new Error(`${app.title} is missing its backend folder`)
    if (this.modeOf(app) === 'dev' && !app.frontend) throw new Error(`${app.title} is missing its frontend folder`)
    // From the phone: start only, never stop anything (not even our own copy).
    if (onlyIfStopped && this.isLive(app.slug)) return
    // Setup already underway (warm-up)? Let it finish rather than run it twice.
    await this.preparing.get(app.slug)?.catch(() => {})
    // A fresh start: stop our own copy first.
    const hadOwn = this.isLive(app.slug)
    await this.stop(app.slug)
    this.modes.set(app.slug, this.modeOf(app))
    for (const port of this.portsOf(app)) await this.claimPort(app, port, hadOwn)
    if (this.modeOf(app) === 'dev') {
      if (!app.installed) await this.npmInstall(app)
      this.spawnPart(app, 'be', env)
      this.spawnPart(app, 'fe', {})
    } else {
      this.spawnPart(app, 'be', env)
    }
  }

  /** Make sure `port` is free for this app. A leftover copy of the same app is
   *  stopped; anything else is left alone and reported (PORT_BUSY). */
  async claimPort(app, port, justStopped = false) {
    // Something we just stopped can take a moment to let go.
    for (let i = 0; justStopped && i < 20 && await portInUse(port); i++) await sleep(250)
    if (!await portInUse(port)) return
    const holders = await listeners(port)
    const own = holders.filter(p => isOwnCopy(app, p))
    const foreign = holders.filter(p => !isOwnCopy(app, p))
    if (foreign.length || !holders.length) throw portBusy(port, foreign)
    const part = port === app.bePort ? 'be' : 'fe'
    const entry = this.procs.get(this.key(app.slug, part)) || { log: [], state: 'stopped' }
    this.procs.set(this.key(app.slug, part), entry)
    this.push(entry, `port ${port}: stopping a leftover copy of this app — ${own.map(p => `${p.name} (pid ${p.pid})`).join(', ')}`)
    await Promise.all(own.map(p => killTree(p.pid)))
    for (let i = 0; i < 40 && await portInUse(port); i++) await sleep(250)
    if (await portInUse(port)) throw portBusy(port, await listeners(port))
  }

  async restart(app, env) {
    return this.start(app, env)
  }

  /** Restart only the app's service, e.g. so it picks up new AI keys. Its
   *  screens (and any window showing them) stay as they are. */
  async restartBackend(app, env) {
    const k = this.key(app.slug, 'be')
    const entry = this.procs.get(k)
    if (!entry?.child) return false
    const exited = new Promise(resolve => entry.child.once('exit', resolve))
    await this.kill(k)
    await Promise.race([exited, sleep(5000)])
    for (let i = 0; i < 20 && await portInUse(app.bePort); i++) await sleep(250)
    this.spawnPart(app, 'be', env)
    return true
  }

  /** One-time setup without starting: install the screens' packages and build
   *  the service. Safe to call more than once; it only does what's missing.
   *  A published build needs neither. */
  prepare(app) {
    if (this.preparing.has(app.slug)) return this.preparing.get(app.slug)
    const job = (async () => {
      if (this.modeOf(app) === 'published') return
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

  /** With a lockfile, `npm ci` (the exact versions it pins); if that fails
   *  (e.g. the lockfile is out of step with package.json), `npm install`. */
  async npmInstall(app) {
    const ci = fs.existsSync(path.join(app.frontend, 'package-lock.json'))
    if (ci) {
      try { return await this.npmRun(app, 'ci') } catch { /* fall back below */ }
    }
    return this.npmRun(app, 'install')
  }

  npmRun(app, verb) {
    return new Promise((resolve, reject) => {
      const k = this.key(app.slug, 'fe')
      const entry = { child: null, log: this.procs.get(k)?.log?.slice(-50) || [], state: 'installing' }
      this.procs.set(k, entry)
      const line = `npm ${verb} --no-audit --no-fund`
      this.push(entry, `$ ${line} (first run)`)
      this.onChange()
      const child = isWin
        ? spawn('cmd.exe', ['/d', '/s', '/c', line], { cwd: app.frontend, windowsHide: true })
        : spawn('npm', line.split(' ').slice(1), { cwd: app.frontend })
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

  /** Stop one process this launcher started, with its children. Resolves once it has exited (or after 8 s). */
  kill(k) {
    const entry = this.procs.get(k)
    if (!entry?.child) return Promise.resolve()
    entry.stopping = true
    const child = entry.child
    const exited = new Promise(resolve => { if (!child.pid || child.exitCode !== null) resolve(); else child.once('exit', resolve) })
    if (isWin) execFile('taskkill', ['/PID', String(child.pid), '/T', '/F'], { windowsHide: true }, () => {})
    else {
      try { process.kill(-child.pid, 'SIGTERM') } catch { try { child.kill('SIGTERM') } catch { /* gone */ } }
      setTimeout(() => { if (child.exitCode === null) { try { process.kill(-child.pid, 'SIGKILL') } catch { /* gone */ } } }, 5000).unref()
    }
    return Promise.race([exited, sleep(8000)])
  }

  async stopAll() {
    await Promise.all([...this.procs.keys()].map(k => this.kill(k)))
  }

  /** Last resort on exit (synchronous): kill every tree we started. */
  killAllSync() {
    for (const entry of this.procs.values()) {
      const pid = entry.child?.pid
      if (!pid) continue
      try {
        if (isWin) execFileSync('taskkill', ['/PID', String(pid), '/T', '/F'], { windowsHide: true, stdio: 'ignore', timeout: 5000 })
        else process.kill(-pid, 'SIGKILL')
      } catch { /* already gone */ }
    }
    this.writeState({})
  }

  // ── Remembered PIDs (cleanup after a launcher crash) ──
  readState() {
    if (!this.stateFile) return {}
    try { return JSON.parse(fs.readFileSync(this.stateFile, 'utf8')) || {} } catch { return {} }
  }
  writeState(s) {
    if (!this.stateFile) return
    try { fs.mkdirSync(path.dirname(this.stateFile), { recursive: true }); fs.writeFileSync(this.stateFile, JSON.stringify(s)) } catch { /* best effort */ }
  }
  remember(pid, app, part) {
    const s = this.readState()
    s[pid] = { slug: app.slug, part, dirs: ownDirs(app), at: Date.now() }
    this.writeState(s)
  }
  forget(pid) {
    const s = this.readState()
    if (s[pid]) { delete s[pid]; this.writeState(s) }
  }

  /** On launch: stop processes a previous (crashed) launcher started and left
   *  running. A PID is only killed if it is still alive AND its command line
   *  still lies in that app's folder (so a reused PID is never touched). */
  async reapLeftovers() {
    const s = this.readState()
    const ours = new Set([...this.procs.values()].map(e => e.child?.pid).filter(Boolean))
    const pids = Object.keys(s).map(Number).filter(p => p && !ours.has(p))
    if (!pids.length) return []
    const killed = []
    for (const pid of pids) {
      const info = await processInfo(pid)
      const rec = s[pid]
      if (info && rec?.dirs?.some(d => info.cmd.toLowerCase().includes(d))) {
        await killTree(pid)
        killed.push({ pid, slug: rec.slug, name: info.name })
      }
    }
    // Forget only what was looked at: anything started meanwhile stays recorded.
    const now = this.readState()
    for (const pid of pids) delete now[pid]
    this.writeState(now)
    return killed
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

const sleep = ms => new Promise(r => setTimeout(r, ms))

/** The folders whose processes count as "this app": its source folder and its published build. Lower-case, with a trailing separator. */
function ownDirs(app) {
  const roots = [app.dir, app.published?.dir].filter(Boolean)
  return roots.flatMap(r => [path.sep, '/'].map(sep => String(r).toLowerCase().replace(/[\\/]+$/, '') + sep))
}
/** A listener is a copy of this app when its command line lies in the app's own folders
 *  (the folder followed by a separator, so "cosmos" doesn't match "cosmos-2"). */
function isOwnCopy(app, p) {
  const cmd = String(p.cmd || '').toLowerCase()
  return !!cmd && ownDirs(app).some(d => cmd.includes(d))
}

function portBusy(port, holders) {
  const who = holders.length ? holders.map(p => `${p.name.replace(/\.exe$/i, '')} (pid ${p.pid})`).join(', ') : 'another program'
  const err = new Error(`Port ${port} is used by ${who}.`)
  err.code = 'PORT_BUSY'
  err.port = port
  err.holders = holders.map(p => ({ pid: p.pid, name: p.name }))
  return err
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
      // netstat is quick; Get-NetTCPConnection under Windows PowerShell can take
      // longer than any sensible timeout. Command lines come from one CIM query.
      execFile('netstat', ['-ano', '-p', 'TCP'], { windowsHide: true, timeout: 15000 }, (e4, out4) => {
        execFile('netstat', ['-ano', '-p', 'TCPv6'], { windowsHide: true, timeout: 15000 }, async (e6, out6) => {
          const pids = new Set()
          for (const line of `${out4 || ''}\n${out6 || ''}`.split(/\r?\n/)) {
            const m = line.trim().match(/^TCP\s+(\S+):(\d+)\s+\S+\s+LISTENING\s+(\d+)$/i)
            if (m && Number(m[2]) === Number(port)) pids.add(Number(m[3]))
          }
          const list = [...pids].filter(pid => pid > 4 && pid !== process.pid)
          resolve(await windowsProcesses(list))
        })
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

/** Name and command line of one process, or null if it isn't running. */
function processInfo(pid) {
  return new Promise(resolve => {
    if (isWin) {
      windowsProcesses([Number(pid)]).then(list => resolve(list.find(p => p.pid === Number(pid) && p.found) || null))
    } else {
      execFile('ps', ['-o', 'comm=,command=', '-p', String(pid)], (err, out) => {
        const l = String(out || '').trim()
        if (err || !l) return resolve(null)
        const [name, ...cmd] = l.split(/\s+/)
        resolve({ pid, name, cmd: cmd.join(' ') })
      })
    }
  })
}

/** Windows: name and command line for each PID, via one CIM query. A PID whose
 *  command line can't be read keeps an empty `cmd`, so it is never mistaken for
 *  one of our apps (and so never killed by the ownership check). */
function windowsProcesses(pids) {
  return new Promise(resolve => {
    if (!pids.length) return resolve([])
    const filter = pids.map(p => `ProcessId=${Number(p)}`).join(' OR ')
    // -EncodedCommand: the script reaches PowerShell intact, whatever its quotes.
    const script = `Get-CimInstance Win32_Process -Filter "${filter}" -ErrorAction SilentlyContinue | ForEach-Object { "$($_.ProcessId)|$($_.Name)|$($_.CommandLine)" }`
    execFile('powershell', ['-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(script, 'utf16le').toString('base64')],
      { windowsHide: true, timeout: 30000 }, (err, out) => {
        const info = new Map()
        for (const l of String(out || '').split(/\r?\n/).map(s => s.trim()).filter(Boolean)) {
          const [pid, name, ...cmd] = l.split('|')
          if (Number(pid)) info.set(Number(pid), { name: name || 'unknown', cmd: cmd.join('|') })
        }
        resolve(pids.map(pid => ({ pid, name: info.get(pid)?.name || 'unknown', cmd: info.get(pid)?.cmd || '', found: info.has(pid) })))
      })
  })
}

/** Kill a process and its children. */
function killTree(pid) {
  return new Promise(resolve => {
    if (isWin) execFile('taskkill', ['/PID', String(pid), '/T', '/F'], { windowsHide: true }, () => resolve())
    else {
      try { process.kill(-pid, 'SIGTERM') } catch { try { process.kill(pid, 'SIGTERM') } catch { /* gone */ } }
      resolve()
    }
  })
}

module.exports = { ProcessManager, portInUse, listeners, killTree, isOwnCopy, ownDirs }
