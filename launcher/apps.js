// The list of apps, read from the repo itself so it never drifts:
//   • tools/standalone/manifest.json  — every generated app (title, ports, icon)
//   • the hand-built apps (and PDF Services, ported from Document Suite), whose ports live in their own config
// Each entry also records where its backend project and frontend live, and
// whether the folder actually exists on disk.
const fs = require('fs')
const path = require('path')

// Run from source, the apps are the folders next to launcher/. Installed, they
// ship inside Atrium's resources folder ("suite"), and each is set up there on
// first run (the installer is per-user, so that folder is writable).
let packaged = false
try { packaged = !!require('electron').app?.isPackaged } catch { /* plain node */ }
const REPO = packaged ? path.join(process.resourcesPath, 'suite') : path.resolve(__dirname, '..')

const HAND_BUILT = [
  { slug: 'travel-manager', title: 'Travel Manager', blurb: 'Trip planning, flight prices and live travel intel, with wardrobe-aware packing lists.', icon: 'airplane-tilt', fePort: 5273, bePort: 5320, palette: ['#0284c7', '#0369a1', '#f59e0b'] },
  { slug: 'wardrobe-manager', title: 'Wardrobe Manager', blurb: 'Catalogue clothes from photos, get outfits for the weather, build packing lists.', icon: 't-shirt', fePort: 5274, bePort: 5321, palette: ['#db2777', '#be185d', '#8b5cf6'] },
  { slug: 'inkreel', title: 'InkReel', blurb: 'Napkin-style visual documents, plus Video Studio: documents into narrated videos.', icon: 'film-strip', fePort: 5275, bePort: 5322, palette: ['#1e293b', '#0f172a', '#f43f5e'] },
  { slug: 'pdf-services', title: 'PDF Services', blurb: 'Convert, merge, split, shrink, protect and redact PDFs — and read scanned pages with OCR. All on this computer.', icon: 'file-pdf', fePort: 5302, bePort: 5352, palette: ['#126f78', '#0f565e', '#158a92'] },
  { slug: 'signature-studio', title: 'Signature Studio', blurb: 'Email signatures and business cards designed by AI from your details and logo — or copy the format of one you like. Ten at a time; shortlist the best.', icon: 'signature', fePort: 5304, bePort: 5354, palette: ['#7c3aed', '#6d28d9', '#158a92'] },
]

function readJson(file) {
  try { return JSON.parse(fs.readFileSync(file, 'utf8')) } catch { return null }
}

function findBackendProject(slug) {
  const be = path.join(REPO, slug, 'backend')
  if (!fs.existsSync(be)) return null
  for (const dir of fs.readdirSync(be, { withFileTypes: true })) {
    if (!dir.isDirectory()) continue
    const full = path.join(be, dir.name)
    const proj = fs.readdirSync(full).find(f => f.endsWith('.csproj'))
    if (proj) return { dir: full, csproj: path.join(full, proj), name: dir.name }
  }
  return null
}

// Ports actually configured in the app's own files win over the list above.
function portsFromDisk(slug, backend) {
  const out = {}
  const vite = path.join(REPO, slug, 'frontend', 'vite.config.ts')
  if (fs.existsSync(vite)) {
    const m = fs.readFileSync(vite, 'utf8').match(/port:\s*(\d+)/)
    if (m) out.fePort = Number(m[1])
  }
  if (backend) {
    const ls = readJson(path.join(backend.dir, 'Properties', 'launchSettings.json'))
    const url = ls && Object.values(ls.profiles || {}).map(p => p.applicationUrl).find(Boolean)
    const m = url && String(url).match(/localhost:(\d+)/)
    if (m) out.bePort = Number(m[1])
  }
  return out
}

// The manifest names Bootstrap Icons (the parent site's set); the launcher
// draws Phosphor. Unknown names fall back to a neutral grid.
const PHOSPHOR = {
  'flower1': 'plant', 'person-vcard': 'identification-card', 'upc-scan': 'barcode', 'tag': 'tag',
  'house-door': 'house', 'list-check': 'list-checks', 'easel': 'chalkboard-simple', 'calendar-event': 'calendar-star',
  'cup-hot': 'cooking-pot', 'receipt': 'receipt', 'mortarboard': 'graduation-cap', 'heart-pulse': 'heartbeat',
  'book': 'book-open', 'calendar3': 'calendar-dots', 'chat-dots': 'chats-circle', 'diagram-3': 'tree-structure',
  'file-earmark-richtext': 'article', 'globe': 'planet', 'search': 'magnifying-glass', 'robot': 'robot',
  'journal-text': 'notebook', 'image': 'image', 'megaphone': 'megaphone', 'boxes': 'package', 'terminal': 'terminal-window',
}
const iconName = icon => PHOSPHOR[String(icon || '').replace(/^bi-/, '')] || 'squares-four'

function loadApps() {
  const manifest = readJson(path.join(REPO, 'tools', 'standalone', 'manifest.json'))
  const generated = (manifest?.apps || []).map(a => ({
    slug: a.slug, title: a.title, blurb: a.blurb, icon: iconName(a.icon),
    fePort: a.fePort, bePort: a.bePort, palette: a.palette || [],
    homePath: a.pages?.[0]?.path || '/',
  }))
  const hand = HAND_BUILT.map(a => ({ ...a, homePath: '/' }))
  const seen = new Set()
  return [...hand, ...generated]
    .filter(a => !seen.has(a.slug) && seen.add(a.slug))
    .map(a => {
      const backend = findBackendProject(a.slug)
      const frontend = path.join(REPO, a.slug, 'frontend')
      return {
        ...a,
        ...portsFromDisk(a.slug, backend),
        dir: path.join(REPO, a.slug),
        backend,
        frontend: fs.existsSync(path.join(frontend, 'package.json')) ? frontend : null,
        exists: fs.existsSync(path.join(REPO, a.slug)),
        installed: fs.existsSync(path.join(frontend, 'node_modules', '.bin')),
      }
    })
    .sort((x, y) => x.fePort - y.fePort)
}

module.exports = { loadApps, REPO }
