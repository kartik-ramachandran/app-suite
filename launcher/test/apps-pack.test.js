const test = require('node:test')
const assert = require('node:assert')
const fs = require('fs')
const os = require('os')
const path = require('path')
const { pack, unpack, otherPlatform } = require('../apps-pack')

function tmp() { return fs.mkdtempSync(path.join(os.tmpdir(), 'atrium-pack-')) }
function write(file, text) { fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, text) }
function tree(dir, base = dir, out = {}) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name)
    if (e.isDirectory()) tree(p, base, out)
    else if (e.name !== '.atrium-pack-id') out[path.relative(base, p).split(path.sep).join('/')] = fs.readFileSync(p, 'utf8')
  }
  return out
}

test('only other platforms\' native folders are dropped', () => {
  assert.equal(otherPlatform('runtimes/linux-x64/native/libpdfium.so'), true)
  assert.equal(otherPlatform('runtimes/osx/native/x.dylib'), true)
  assert.equal(otherPlatform('runtimes/win-x86/native/x.dll'), true)
  assert.equal(otherPlatform('runtimes/win-x64/native/pdfium.dll'), false)
  assert.equal(otherPlatform('runtimes/win/lib/net10.0/System.Drawing.dll'), false)
  assert.equal(otherPlatform('App.dll'), false)
})

test('pack stores shared files once and unpack rebuilds every app exactly', () => {
  const root = tmp(), dist = path.join(root, 'dist'), out = path.join(root, 'pack'), target = path.join(root, 'apps')
  for (const slug of ['alpha', 'beta']) {
    write(path.join(dist, slug, 'atrium-build.json'), JSON.stringify({ slug, dll: `${slug}.dll` }))
    write(path.join(dist, slug, `${slug}.dll`), `code of ${slug}`)
    write(path.join(dist, slug, 'Shared.dll'), 'the same library in both')
    write(path.join(dist, slug, 'wwwroot', 'index.html'), `<p>${slug}</p>`)
    write(path.join(dist, slug, 'runtimes', 'win-x64', 'native', 'pdfium.dll'), 'windows native')
    write(path.join(dist, slug, 'runtimes', 'linux-x64', 'native', 'libpdfium.so'), 'linux native')
  }
  write(path.join(dist, 'half-built', 'x.dll'), 'no atrium-build.json: skipped')

  const s = pack(dist, out)
  assert.equal(s.apps, 2)
  assert.equal(fs.readdirSync(path.join(out, 'store')).length, 8) // 3 own files per app, plus 1 shared library and 1 shared native
  assert.deepEqual(unpack(out, target), { rebuilt: ['alpha', 'beta'], failed: [] })

  for (const slug of ['alpha', 'beta']) {
    const want = tree(path.join(dist, slug))
    delete want['runtimes/linux-x64/native/libpdfium.so']
    assert.deepEqual(tree(path.join(target, slug)), want)
  }
  assert.equal(fs.existsSync(path.join(target, 'half-built')), false)

  // Already unpacked: nothing to do. A changed build: only that app is redone.
  assert.deepEqual(unpack(out, target).rebuilt, [])
  write(path.join(dist, 'beta', 'beta.dll'), 'new code of beta')
  pack(dist, out)
  assert.deepEqual(unpack(out, target).rebuilt, ['beta'])
  assert.equal(fs.readFileSync(path.join(target, 'beta', 'beta.dll'), 'utf8'), 'new code of beta')
  fs.rmSync(root, { recursive: true, force: true })
})
