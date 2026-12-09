// Copies the Phosphor icon font into renderer/vendor/phosphor.
//
// The window and the phone page are both served from renderer/, and the page's
// Content-Security-Policy only allows its own files, so the icons have to live
// there — not on a CDN, and not in node_modules where the phone server can't
// reach. Only the woff2 font is kept (Electron and every current phone browser
// read it), which keeps each weight to ~150 KB instead of ~6 MB.
//
// Runs on `npm install` and before `npm start`; the output is git-ignored.
const fs = require('fs')
const path = require('path')

const WEIGHTS = { regular: 'Phosphor', bold: 'Phosphor-Bold', fill: 'Phosphor-Fill' }
const OUT = path.join(__dirname, '..', 'renderer', 'vendor', 'phosphor')

let copied = 0
for (const [weight, font] of Object.entries(WEIGHTS)) {
  const css = require.resolve(`@phosphor-icons/web/${weight}`)
  const src = path.dirname(css)
  const dest = path.join(OUT, weight)
  fs.mkdirSync(dest, { recursive: true })

  const woff2 = path.join(src, `${font}.woff2`)
  const target = path.join(dest, `${font}.woff2`)
  if (!fs.existsSync(target) || fs.statSync(target).size !== fs.statSync(woff2).size) {
    fs.copyFileSync(woff2, target)
    copied++
  }

  // Point @font-face at the woff2 only; the ttf/woff/svg fallbacks aren't copied.
  const style = fs.readFileSync(css, 'utf8')
    .replace(/src:\s*url\("\.\/[^"]+\.woff2"\) format\("woff2"\),[\s\S]*?;/, `src: url("./${font}.woff2") format("woff2");`)
  if (!style.includes(`src: url("./${font}.woff2") format("woff2");`)) {
    throw new Error(`Phosphor ${weight}: @font-face layout changed — update scripts/vendor-icons.js`)
  }
  fs.writeFileSync(path.join(dest, 'style.css'), style)
}
// LICENSE sits at the package root, outside the "./*" → "./src/*" export map.
fs.copyFileSync(path.join(path.dirname(require.resolve('@phosphor-icons/web/regular')), '..', '..', 'LICENSE'), path.join(OUT, 'LICENSE'))
console.log(`Phosphor icons ready in renderer/vendor/phosphor${copied ? ` (${copied} font${copied === 1 ? '' : 's'} copied)` : ''}`)
