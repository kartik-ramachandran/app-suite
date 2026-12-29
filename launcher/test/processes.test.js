// Port ownership: a start never kills someone else's program.
const test = require('node:test')
const assert = require('node:assert')
const net = require('net')
const os = require('os')
const fs = require('fs')
const path = require('path')
const { ProcessManager, isOwnCopy } = require('../processes')

test('a listener counts as the app only when its command line is in the app folder', () => {
  const app = { dir: path.join('C:', 'repo', 'cosmos'), published: { dir: path.join('C:', 'dist', 'cosmos') } }
  assert.ok(isOwnCopy(app, { cmd: `dotnet ${path.join('C:', 'repo', 'cosmos', 'backend', 'x.dll')}` }))
  assert.ok(isOwnCopy(app, { cmd: `dotnet ${path.join('C:', 'dist', 'cosmos', 'Cosmos.Api.dll')}` }))
  assert.ok(!isOwnCopy(app, { cmd: `node ${path.join('C:', 'repo', 'cosmos-2', 'vite.js')}` }), 'a sibling folder is not the app')
  assert.ok(!isOwnCopy(app, { cmd: '' }))
  assert.ok(!isOwnCopy(app, { cmd: 'C:\\Program Files\\Other\\other.exe' }))
})

test('a foreign program on the port makes the start fail with PORT_BUSY and is left running', async () => {
  const squatter = net.createServer().listen(0, '127.0.0.1')
  await new Promise(r => squatter.once('listening', r))
  const port = squatter.address().port
  const dataRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'atrium-procs-'))
  const pm = new ProcessManager({ dataRoot, onChange: () => {}, stateFile: path.join(dataRoot, 'running.json') })
  const app = { slug: 'demo', title: 'Demo', dir: path.join(dataRoot, 'demo'), bePort: port, fePort: port + 1, backend: { dir: dataRoot, csproj: 'x.csproj' }, frontend: dataRoot, installed: true,
    published: { dir: path.join(dataRoot, 'pub'), dll: path.join(dataRoot, 'pub', 'Demo.dll') } }
  await assert.rejects(pm.start(app, {}), err => err.code === 'PORT_BUSY' && err.port === port && /Port \d+ is used by/.test(err.message))
  assert.ok(squatter.listening, 'the other program is still running')
  squatter.close()
  fs.rmSync(dataRoot, { recursive: true, force: true })
})
