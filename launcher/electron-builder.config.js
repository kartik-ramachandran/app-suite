// Builds the Windows installer: `npm run dist` -> dist/Atrium-Setup-<version>.exe
//
// Atrium's users aren't developers, so the installer ships every app READY-BUILT
// (scripts/build-apps.mjs -> apps-dist -> apps-pack.js -> apps-pack, each
// distinct file stored once) and its own .NET runtime
// (scripts/stage-runtime.mjs -> runtime): nothing to install first, no source,
// no dev tools. The build stops if any listed app has no ready-built copy.
// Per-user install, so the data folder is writable.
const path = require('path')
const fs = require('fs')
const { loadApps } = require('./apps')

const apps = loadApps().filter(a => a.exists)
const DIST = path.join(__dirname, 'apps-dist')
const RUNTIME = path.join(__dirname, 'runtime')
if (require.main !== module) {
  const notBuilt = apps.filter(a => !fs.existsSync(path.join(DIST, a.slug, 'atrium-build.json'))).map(a => a.slug)
  if (notBuilt.length) throw new Error(`No ready-built copy of: ${notBuilt.join(', ')}. Run npm run build-apps first.`)
  if (!fs.existsSync(path.join(__dirname, 'apps-pack', 'apps', `${apps[0].slug}.json`))) throw new Error('Apps not packed. Run node apps-pack.js first.')
  if (!fs.existsSync(path.join(RUNTIME, 'dotnet.exe'))) throw new Error('No bundled runtime. Run node scripts/stage-runtime.mjs first.')
}

module.exports = {
  appId: 'io.github.kartik-ramachandran.atrium',
  productName: 'Atrium',
  copyright: 'Kartik Ramachandran',
  directories: { output: 'dist' },
  files: ['*.js', '!electron-builder.config.js', 'renderer/**', 'package.json'],
  asar: true,
  extraResources: [
    // The app list (generated apps' titles, ports and icons) — no app source ships.
    { from: '../tools/standalone', to: 'suite/tools/standalone', filter: ['manifest.json'] },
    // Every app, ready-built and stored once (scripts: apps-pack.js); set up on first run.
    { from: 'apps-pack', to: 'apps-pack' },
    // The .NET runtime they run on.
    { from: 'runtime', to: 'dotnet' },
  ],
  win: { target: [{ target: 'nsis', arch: ['x64'] }], icon: 'renderer/assets/atrium.ico' },
  nsis: {
    oneClick: true,
    installerIcon: 'renderer/assets/atrium.ico',
    uninstallerIcon: 'renderer/assets/atrium.ico',
    perMachine: false,
    shortcutName: 'Atrium',
    uninstallDisplayName: 'Atrium',
    artifactName: 'Atrium-Setup-${version}.exe',
  },
}

if (require.main === module) console.log(apps.length, 'apps:', apps.map(a => a.slug).join(', '))
