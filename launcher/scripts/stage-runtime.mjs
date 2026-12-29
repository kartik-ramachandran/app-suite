#!/usr/bin/env node
// Copies a private .NET runtime into launcher/runtime/, which the installer ships
// as resources/dotnet. Installed Atrium runs every ready-built app on it, so the
// people who install Atrium don't have to install .NET (or anything) first.
//
//   node scripts/stage-runtime.mjs            # newest 10.x on this computer
//   node scripts/stage-runtime.mjs --major 10
//
// It takes the runtime already installed here (the .NET runtime is MIT licensed
// and redistributable): dotnet.exe, host/fxr, and the Microsoft.NETCore.App and
// Microsoft.AspNetCore.App shared frameworks of one version, plus the licence files.
import fs from 'node:fs'
import path from 'node:path'
import { execFileSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'

const here = path.dirname(fileURLToPath(import.meta.url))
const out = path.resolve(here, '..', 'runtime')
const major = Number((process.argv.find((a, i) => process.argv[i - 1] === '--major')) || 10)

function dotnetRoot() {
  if (process.env.DOTNET_ROOT && fs.existsSync(process.env.DOTNET_ROOT)) return process.env.DOTNET_ROOT
  try {
    const where = execFileSync(process.platform === 'win32' ? 'where' : 'which', ['dotnet'], { encoding: 'utf8' }).split(/\r?\n/)[0].trim()
    return path.dirname(fs.realpathSync(where))
  } catch { throw new Error('Can’t find dotnet on this computer. Install the .NET 10 SDK to build Atrium.') }
}

const newest = dir => {
  const versions = fs.existsSync(dir) ? fs.readdirSync(dir).filter(v => new RegExp(`^${major}\\.\\d+\\.\\d+$`).test(v)) : []
  versions.sort((a, b) => a.split('.').map(Number).reduce((r, n, i) => r || n - b.split('.').map(Number)[i], 0))
  return versions.at(-1)
}

const root = dotnetRoot()
const core = newest(path.join(root, 'shared', 'Microsoft.NETCore.App'))
const asp = newest(path.join(root, 'shared', 'Microsoft.AspNetCore.App'))
const fxr = newest(path.join(root, 'host', 'fxr'))
if (!core || !asp || !fxr) throw new Error(`No .NET ${major} runtime (with ASP.NET Core) in ${root}.`)

fs.rmSync(out, { recursive: true, force: true })
const copy = rel => fs.cpSync(path.join(root, rel), path.join(out, rel), { recursive: true })
copy(process.platform === 'win32' ? 'dotnet.exe' : 'dotnet')
for (const f of ['LICENSE.txt', 'ThirdPartyNotices.txt']) if (fs.existsSync(path.join(root, f))) copy(f)
copy(path.join('host', 'fxr', fxr))
copy(path.join('shared', 'Microsoft.NETCore.App', core))
copy(path.join('shared', 'Microsoft.AspNetCore.App', asp))

let bytes = 0
const walk = d => { for (const e of fs.readdirSync(d, { withFileTypes: true })) { const p = path.join(d, e.name); e.isDirectory() ? walk(p) : (bytes += fs.statSync(p).size) } }
walk(out)
console.log(`Runtime ${core} (ASP.NET Core ${asp}) staged in ${out}: ${(bytes / 1048576).toFixed(0)} MB`)
