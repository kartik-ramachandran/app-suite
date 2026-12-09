// Builds the Windows installer: `npm run dist` -> dist/Atrium-Setup-<version>.exe
//
// The installer carries Atrium and the source of every app it lists (not their
// installed packages or build output); on first run Atrium sets each app up,
// exactly as when run from source. Per-user install, so that folder is writable.
const path = require('path')
const { loadApps } = require('./apps')

const slugs = loadApps().filter(a => a.exists).map(a => a.slug)
const SKIP = ['node_modules', 'bin', 'obj', 'dist', 'data', 'test-results', '.vite']

module.exports = {
  appId: 'io.github.kartik-ramachandran.atrium',
  productName: 'Atrium',
  copyright: 'Kartik Ramachandran',
  directories: { output: 'dist' },
  files: ['*.js', '!electron-builder.config.js', 'renderer/**', 'package.json'],
  asar: true,
  extraResources: [
    {
      from: '..',
      to: 'suite',
      filter: [
        ...slugs.map(s => `${s}/**`),
        'tools/standalone/manifest.json',
        ...SKIP.map(d => `!**/${d}/**`),
        '!**/*.db', '!**/*.db-*', '!**/*.log', '!**/appsettings.Development.json',
        // Never ship keys: EMMD Studio makes its own sealing key on first run.
        '!**/*.pem', '!**/*.key', '!**/*.pfx', '!**/*.p12', '!**/.env*',
      ],
    },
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

if (require.main === module) console.log(slugs.length, 'apps:', slugs.join(', '), path.resolve(__dirname, '..'))
