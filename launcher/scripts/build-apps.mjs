#!/usr/bin/env node
// Release builds of the apps, for Atrium's production mode.
//
//   node scripts/build-apps.mjs                 # every app
//   node scripts/build-apps.mjs plant-doctor cosmos
//   node scripts/build-apps.mjs --out D:\atrium-apps --skip-install
//   npm run build-apps -- plant-doctor
//
// For each app:
//   1. frontend: `npm ci` (or `npm install` when there's no package-lock.json)
//      if node_modules is missing (or --install), then `npm run build`;
//   2. backend:  `dotnet publish -c Release -o <out>/<slug>.building`;
//   3. the built screens (frontend/dist) are copied into the publish output's
//      wwwroot, so ONE process (`dotnet <App>.dll`) serves API + screens;
//   4. user config/data never ship: appsettings.json, appsettings.*.json
//      (except .example) and *.db are removed from the output;
//   5. atrium-build.json is written and the folder swapped in for <out>/<slug>.
//
// <out> defaults to launcher/apps-dist (env ATRIUM_APPS_DIST overrides it —
// the launcher reads the same variable). Atrium runs an app from there when
// its folder is complete, and falls back to dev mode (dotnet run + Vite)
// otherwise; the card shows which. Apps whose service doesn't serve the SPA
// (no MapFallbackToFile in Program.cs) are skipped: they stay in dev mode.
//
// The source folders are only read (plus node_modules/dist from the build).
// Stop an app in Atrium before rebuilding it: a running build is locked on Windows.
import { spawn } from 'node:child_process'
import fs from 'node:fs'
import path from 'node:path'
import { createRequire } from 'node:module'
import { fileURLToPath } from 'node:url'

const require = createRequire(import.meta.url)
const HERE = path.dirname(fileURLToPath(import.meta.url))
const { loadApps } = require(path.join(HERE, '..', 'apps.js'))
const isWin = process.platform === 'win32'

// ── arguments ──
const argv = process.argv.slice(2)
const opts = { out: process.env.ATRIUM_APPS_DIST || path.join(HERE, '..', 'apps-dist'), install: false, skipInstall: false, keepGoing: true, slugs: [] }
for (let i = 0; i < argv.length; i++) {
  const a = argv[i]
  if (a === '--out') opts.out = argv[++i]
  else if (a === '--install') opts.install = true
  else if (a === '--skip-install') opts.skipInstall = true
  else if (a === '--fail-fast') opts.keepGoing = false
  else if (a === '-h' || a === '--help') { console.log(fs.readFileSync(fileURLToPath(import.meta.url), 'utf8').split('\n').slice(1, 27).join('\n')); process.exit(0) }
  else if (a.startsWith('-')) { console.error(`unknown option ${a}`); process.exit(2) }
  else opts.slugs.push(a)
}
opts.out = path.resolve(opts.out)

function run(cmd, args, cwd) {
  return new Promise((resolve, reject) => {
    const [c, a] = isWin && cmd === 'npm' ? ['cmd.exe', ['/d', '/s', '/c', ['npm', ...args].join(' ')]] : [cmd, args]
    console.log(`  $ ${cmd} ${args.join(' ')}   (${path.relative(process.cwd(), cwd) || '.'})`)
    const child = spawn(c, a, { cwd, stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true })
    let tail = ''
    const keep = d => { tail = (tail + d).slice(-6000) }
    child.stdout.on('data', keep); child.stderr.on('data', keep)
    child.on('error', reject)
    child.on('exit', code => (code === 0 ? resolve() : reject(new Error(`${cmd} ${args[0]} failed (${code})\n${tail.trim().split(/\r?\n/).slice(-25).join('\n')}`))))
  })
}

function assemblyName(csproj) {
  const xml = fs.readFileSync(csproj, 'utf8')
  const m = xml.match(/<AssemblyName>\s*([^<\s]+)\s*<\/AssemblyName>/)
  return (m ? m[1] : path.basename(csproj, '.csproj')) + '.dll'
}

function servesSpa(projectDir) {
  const program = path.join(projectDir, 'Program.cs')
  return fs.existsSync(program) && /MapFallbackToFile\s*\(/.test(fs.readFileSync(program, 'utf8'))
}

/** Remove user config and data from a publish output. */
function scrub(dir) {
  for (const name of fs.readdirSync(dir)) {
    const full = path.join(dir, name)
    if (/^appsettings(\..+)?\.json$/i.test(name) && !/\.example\.json$/i.test(name)) fs.rmSync(full, { force: true })
    else if (/\.db(-shm|-wal|-journal)?$/i.test(name)) fs.rmSync(full, { force: true })
  }
}

async function buildOne(app) {
  if (!app.backend) throw new Error('no backend project')
  if (!app.frontend) throw new Error('no frontend')
  if (!servesSpa(app.backend.dir)) return { skipped: 'its service does not serve the built screens (no MapFallbackToFile in Program.cs) — it stays in dev mode' }

  // 1. screens
  const hasModules = fs.existsSync(path.join(app.frontend, 'node_modules', '.bin'))
  if (opts.install || (!hasModules && !opts.skipInstall)) {
    const ci = fs.existsSync(path.join(app.frontend, 'package-lock.json'))
    await run('npm', [ci ? 'ci' : 'install', '--no-audit', '--no-fund'], app.frontend)
  }
  await run('npm', ['run', 'build'], app.frontend)
  const dist = path.join(app.frontend, 'dist')
  if (!fs.existsSync(path.join(dist, 'index.html'))) throw new Error('npm run build produced no dist/index.html')

  // 2. service
  const staging = path.join(opts.out, `${app.slug}.building`)
  fs.rmSync(staging, { recursive: true, force: true })
  fs.mkdirSync(staging, { recursive: true })
  await run('dotnet', ['publish', app.backend.csproj, '-c', 'Release', '-o', staging, '-nologo', '-v', 'q'], app.backend.dir)
  const dll = assemblyName(app.backend.csproj)
  if (!fs.existsSync(path.join(staging, dll))) throw new Error(`publish produced no ${dll}`)

  // 3. screens into wwwroot (the service's web root when run from this folder)
  fs.cpSync(dist, path.join(staging, 'wwwroot'), { recursive: true, force: true })
  // 4. never ship user config or data
  scrub(staging)
  // 5. marker + swap
  fs.writeFileSync(path.join(staging, 'atrium-build.json'), JSON.stringify({
    slug: app.slug, dll, builtAt: new Date().toISOString(), source: app.dir, bePort: app.bePort,
  }, null, 2))
  const final = path.join(opts.out, app.slug)
  try { fs.rmSync(final, { recursive: true, force: true }) } catch (err) {
    throw new Error(`could not replace ${final} (is the app running in Atrium? stop it first): ${err.message}`)
  }
  fs.renameSync(staging, final)
  return { dir: final, dll }
}

const all = loadApps().filter(a => a.exists)
const unknown = opts.slugs.filter(s => !all.some(a => a.slug === s))
if (unknown.length) { console.error(`unknown app(s): ${unknown.join(', ')}`); process.exit(2) }
const chosen = opts.slugs.length ? all.filter(a => opts.slugs.includes(a.slug)) : all
fs.mkdirSync(opts.out, { recursive: true })
console.log(`Building ${chosen.length} app(s) into ${opts.out}\n`)

const results = []
for (const app of chosen) {
  console.log(`▸ ${app.slug}`)
  const t0 = Date.now()
  try {
    const r = await buildOne(app)
    results.push({ slug: app.slug, ...r })
    console.log(r.skipped ? `  skipped: ${r.skipped}\n` : `  ok (${Math.round((Date.now() - t0) / 1000)} s) → ${r.dir}\n`)
  } catch (err) {
    results.push({ slug: app.slug, error: err.message })
    console.log(`  FAILED: ${err.message}\n`)
    fs.rmSync(path.join(opts.out, `${app.slug}.building`), { recursive: true, force: true })
    if (!opts.keepGoing) break
  }
}

const failed = results.filter(r => r.error), skipped = results.filter(r => r.skipped)
console.log(`Done: ${results.length - failed.length - skipped.length} built, ${skipped.length} skipped, ${failed.length} failed.`)
for (const r of skipped) console.log(`  skipped ${r.slug}: ${r.skipped}`)
for (const r of failed) console.log(`  failed  ${r.slug}: ${r.error.split('\n')[0]}`)
process.exitCode = failed.length ? 1 : 0
