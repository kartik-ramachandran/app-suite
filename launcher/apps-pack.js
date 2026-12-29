// Ready-built apps, stored once.
//
// Built apps share most of their files (the same .NET libraries, the same native
// PDF and image code), so shipping 43 separate folders would make a multi-GB
// installer of mostly duplicates. pack() turns apps-dist into:
//
//   <pack>/store/<sha256>         every distinct file, once
//   <pack>/apps/<slug>.json       { build, files: [[relative path, sha256, size]] }
//
// and unpack() rebuilds each app's folder from it on first run: hard links to
// the stored file when the folders are on the same drive (instant, no extra
// space), a copy otherwise. Only 64-bit Windows native files are kept.
const fs = require('fs')
const path = require('path')
const crypto = require('crypto')

const KEEP_RUNTIMES = new Set(['win', 'win-x64'])

/** True for runtimes/<rid>/... folders for other platforms, which never load here. */
function otherPlatform(rel) {
  const parts = rel.split('/')
  return parts[0] === 'runtimes' && parts.length > 1 && !KEEP_RUNTIMES.has(parts[1])
}

function walk(dir, base = dir, out = []) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name)
    if (e.isDirectory()) walk(p, base, out)
    else if (e.isFile()) out.push(path.relative(base, p).split(path.sep).join('/'))
  }
  return out
}

const sha256 = file => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex')

/** apps-dist -> pack. Returns { apps, files, bytes, uniqueBytes }. */
function pack(distDir, packDir) {
  fs.rmSync(packDir, { recursive: true, force: true })
  fs.mkdirSync(path.join(packDir, 'store'), { recursive: true })
  fs.mkdirSync(path.join(packDir, 'apps'), { recursive: true })
  const stats = { apps: 0, files: 0, bytes: 0, uniqueBytes: 0 }
  for (const slug of fs.readdirSync(distDir).sort()) {
    const appDir = path.join(distDir, slug)
    if (!fs.existsSync(path.join(appDir, 'atrium-build.json'))) continue
    const files = []
    for (const rel of walk(appDir).sort()) {
      if (otherPlatform(rel)) continue
      const src = path.join(appDir, rel)
      const hash = sha256(src)
      const size = fs.statSync(src).size
      const stored = path.join(packDir, 'store', hash)
      if (!fs.existsSync(stored)) { fs.copyFileSync(src, stored); stats.uniqueBytes += size }
      files.push([rel, hash, size])
      stats.files++; stats.bytes += size
    }
    const build = JSON.parse(fs.readFileSync(path.join(appDir, 'atrium-build.json'), 'utf8'))
    // The build id changes whenever any file does, so unpack() knows to redo the app.
    const id = crypto.createHash('sha256').update(JSON.stringify(files)).digest('hex').slice(0, 16)
    fs.writeFileSync(path.join(packDir, 'apps', `${slug}.json`), JSON.stringify({ slug, id, build, files }))
    stats.apps++
  }
  return stats
}

/**
 * pack -> <targetDir>/<slug>, for every app whose folder is missing or from a
 * different build. Never touches app data (that lives elsewhere). An app that
 * can't be redone (say a copy of it is still running) keeps its old folder.
 * Returns { rebuilt: [slugs], failed: [{ slug, error }] }.
 */
// Windows: virus scanning or indexing briefly holds files just written, so
// renaming their folder can fail with EPERM/EBUSY for a moment. Retry for ~5s.
function renameRetrying(from, to) {
  const deadline = Date.now() + 5000
  for (let wait = 50; ; wait = Math.min(wait * 2, 1000)) {
    try { return fs.renameSync(from, to) } catch (err) {
      if (!['EPERM', 'EBUSY', 'EACCES'].includes(err.code) || Date.now() > deadline) throw err
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, wait)
    }
  }
}

function unpack(packDir, targetDir) {
  const result = { rebuilt: [], failed: [] }
  const manifests = path.join(packDir, 'apps')
  if (!fs.existsSync(manifests)) return result
  fs.mkdirSync(targetDir, { recursive: true })
  for (const name of fs.readdirSync(manifests).sort()) {
    let slug = name.replace(/\.json$/, '')
    try {
      const m = JSON.parse(fs.readFileSync(path.join(manifests, name), 'utf8'))
      slug = m.slug
      const dest = path.join(targetDir, slug)
      try { if (fs.readFileSync(path.join(dest, '.atrium-pack-id'), 'utf8') === m.id) continue } catch { /* not set up yet */ }
      const tmp = `${dest}.unpacking`
      fs.rmSync(tmp, { recursive: true, force: true })
      for (const [rel, hash] of m.files) {
        const to = path.join(tmp, ...rel.split('/'))
        fs.mkdirSync(path.dirname(to), { recursive: true })
        const from = path.join(packDir, 'store', hash)
        try { fs.linkSync(from, to) } catch { fs.copyFileSync(from, to) }
      }
      fs.writeFileSync(path.join(tmp, '.atrium-pack-id'), m.id)
      fs.rmSync(dest, { recursive: true, force: true, maxRetries: 10 })
      renameRetrying(tmp, dest)
      result.rebuilt.push(slug)
    } catch (err) {
      try { fs.rmSync(path.join(targetDir, `${slug}.unpacking`), { recursive: true, force: true, maxRetries: 5 }) } catch { /* next run retries */ }
      result.failed.push({ slug, error: err.message })
    }
  }
  return result
}

module.exports = { pack, unpack, otherPlatform }

if (require.main === module) {
  const [dist = path.join(__dirname, 'apps-dist'), out = path.join(__dirname, 'apps-pack')] = process.argv.slice(2)
  const s = pack(dist, out)
  const gb = n => (n / 2 ** 30).toFixed(2)
  console.log(`Packed ${s.apps} apps: ${s.files} files, ${gb(s.bytes)} GB as ${gb(s.uniqueBytes)} GB stored once, in ${out}`)
}
