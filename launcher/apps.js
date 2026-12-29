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
// Installed = running from the installer's app archive. Not app.isPackaged: that is
// also true for the branded Atrium.exe a source run uses (any renamed electron.exe).
packaged = /[\\/]app\.asar([\\/]|$)/i.test(__dirname)
const REPO = packaged ? path.join(process.resourcesPath, 'suite') : path.resolve(__dirname, '..')

// Published (Release) builds made by scripts/build-apps.mjs: one folder per app
// with the service, its built screens in wwwroot, and atrium-build.json. When
// an app has one, the launcher runs that instead of the dev toolchain.
// Installed, the apps ship stored once (apps-pack.js) and are set up on first run
// in the user's local app folder, next to the install, by prepareApps().
const APPS_DIST = process.env.ATRIUM_APPS_DIST
  ? path.resolve(process.env.ATRIUM_APPS_DIST)
  : packaged
    ? path.join(process.env.LOCALAPPDATA || path.dirname(process.resourcesPath), 'Atrium', 'apps')
    : path.join(__dirname, 'apps-dist')
const APPS_PACK = packaged ? path.join(process.resourcesPath, 'apps-pack') : null

/** Installed: set up (or update) the ready-built apps from the shipped pack.
 *  Quick: files are hard-linked, not copied. Returns { rebuilt, failed }. */
function prepareApps() {
  if (!APPS_PACK || !fs.existsSync(APPS_PACK)) return { rebuilt: [], failed: [] }
  return require('./apps-pack').unpack(APPS_PACK, APPS_DIST)
}

function findPublished(slug) {
  const dir = path.join(APPS_DIST, slug)
  const info = readJson(path.join(dir, 'atrium-build.json'))
  if (!info?.dll) return null
  const dll = path.join(dir, path.basename(info.dll))
  if (!fs.existsSync(dll) || !fs.existsSync(path.join(dir, 'wwwroot', 'index.html'))) return null
  return { dir, dll, builtAt: info.builtAt || null }
}

const HAND_BUILT = [
  { slug: 'travel-manager', title: 'Travel Manager', blurb: 'Trip planning, flight prices and live travel intel, with wardrobe-aware packing lists.', icon: 'airplane-tilt', fePort: 5273, bePort: 5320, palette: ['#0284c7', '#0369a1', '#f59e0b'] },
  { slug: 'wardrobe-manager', title: 'Wardrobe Manager', blurb: 'Catalogue clothes from photos, get outfits for the weather, build packing lists.', icon: 't-shirt', fePort: 5274, bePort: 5321, palette: ['#db2777', '#be185d', '#8b5cf6'] },
  { slug: 'inkreel', title: 'InkReel', blurb: 'Napkin-style visual documents, plus Video Studio: documents into narrated videos.', icon: 'film-strip', fePort: 5275, bePort: 5322, palette: ['#1e293b', '#0f172a', '#f43f5e'] },
  { slug: 'pdf-services', title: 'PDF Services', blurb: 'Convert, merge, split, shrink, protect and redact PDFs — and read scanned pages with OCR. All on this computer.', icon: 'file-pdf', fePort: 5302, bePort: 5352, palette: ['#126f78', '#0f565e', '#158a92'] },
  { slug: 'signature-studio', title: 'Signature Studio', blurb: 'Email signatures and business cards designed by AI from your details and logo — or copy the format of one you like. Ten at a time; shortlist the best.', icon: 'signature', fePort: 5304, bePort: 5354, palette: ['#7c3aed', '#6d28d9', '#158a92'] },
  { slug: 'today', title: 'Today', blurb: 'One morning page: what is due, today\'s meetings and follow-ups, plants to water and people to catch up with, from all your apps.', icon: 'sun-horizon', fePort: 5305, bePort: 5355, palette: ['#126f78', '#0f565e', '#f59e0b'] },
  { slug: 'people', title: 'People', blurb: 'Everyone you know from cards, Life Manager and meetings in one place, with catch-up and birthday nudges.', icon: 'address-book', fePort: 5306, bePort: 5356, palette: ['#126f78', '#0f565e', '#db2777'] },
  { slug: 'home-garage', title: 'Home & Garage', blurb: 'Vehicle registration, inspection, insurance and services, plus the jobs around the house that come round again.', icon: 'garage', fePort: 5307, bePort: 5357, palette: ['#126f78', '#0f565e', '#f59e0b'] },
  { slug: 'home-inventory', title: 'Home Inventory', blurb: 'Everything you own, room by room, with values, receipts and an insurance report.', icon: 'package', fePort: 5308, bePort: 5358, palette: ['#126f78', '#0f565e', '#3b6ea5'] },
  { slug: 'pet-care', title: 'Pet Care', blurb: 'Vaccinations, vet visits, medications and weight for every pet, with reminders.', icon: 'paw-print', fePort: 5309, bePort: 5359, palette: ['#126f78', '#0f565e', '#e86b43'] },
  { slug: 'subscriptions', title: 'Subscriptions', blurb: 'Find the recurring charges in your bank statements, see what they cost, and decide which you still use.', icon: 'repeat', fePort: 5310, bePort: 5360, palette: ['#126f78', '#0f565e', '#f59e0b'] },
  { slug: 'tax-pack', title: 'Tax Pack', blurb: 'Your receipts, bills and subscription charges as categorised yearly totals for your accountant. Not tax advice.', icon: 'receipt', fePort: 5311, bePort: 5361, palette: ['#0f565e', '#0c434a', '#16a34a'] },
  { slug: 'ai-usage', title: 'AI Usage', blurb: 'Tokens and estimated cost of the AI calls your Atrium apps make, by day, app and model.', icon: 'chart-bar', fePort: 5312, bePort: 5362, palette: ['#158a92', '#126f78', '#3b82f6'] },
  { slug: 'backup-restore', title: 'Backup & Restore', blurb: 'Back up every app’s data into one encrypted file — on demand or daily — and restore the apps you choose, with a rollback copy.', icon: 'vault', fePort: 5313, bePort: 5363, palette: ['#126f78', '#0f565e', '#f59e0b'] },
  { slug: 'local-models', title: 'Local Models', blurb: 'Pull, try and remove the Ollama models your apps run on this computer, and choose the one every app uses.', icon: 'cpu', fePort: 5314, bePort: 5364, palette: ['#334155', '#1e293b', '#158a92'] },
  { slug: 'job-hunt', title: 'Job Hunt', blurb: 'CV versions, job ads, honest tailoring with a claim check, an applications board and spoken interview practice.', icon: 'briefcase', fePort: 5315, bePort: 5365, palette: ['#126f78', '#0f565e', '#158a92'] },
  { slug: 'fitness-log', title: 'Fitness Log', blurb: 'Workouts, estimated maxes, pace and records, body weight, and your Kitchen Manager meals beside your training.', icon: 'barbell', fePort: 5316, bePort: 5366, palette: ['#126f78', '#0f565e', '#158a92'] },
  { slug: 'contract-explainer', title: 'Contract Explainer', blurb: 'Contracts in plain language, with verified quotes, computed notice deadlines and reminders. Not legal advice.', icon: 'scroll', fePort: 5317, bePort: 5367, palette: ['#126f78', '#0f565e', '#158a92'] },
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
        published: findPublished(a.slug),
        frontend: fs.existsSync(path.join(frontend, 'package.json')) ? frontend : null,
        // Installed, an app is there when its ready-built copy is (no source ships).
        exists: packaged ? !!findPublished(a.slug) : fs.existsSync(path.join(REPO, a.slug)),
        installed: fs.existsSync(path.join(frontend, 'node_modules', '.bin')),
      }
    })
    .sort((x, y) => x.fePort - y.fePort)
}

module.exports = { loadApps, prepareApps, REPO, APPS_DIST, findPublished }
