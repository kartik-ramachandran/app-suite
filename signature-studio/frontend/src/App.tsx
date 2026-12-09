import { useEffect, useMemo, useRef, useState } from 'react'

// Signature Studio: email signatures designed by AI. Fill in your details, add
// a logo or photo, get ten designs, shortlist the ones you like (saved on this
// computer), and ask for more until one fits.

interface Details {
  fullName: string; jobTitle: string; company: string; department: string; email: string; phone: string; mobile: string
  website: string; address: string; tagline: string; pronouns: string; linkedIn: string; twitter: string; instagram: string
  gitHub: string; calendarLink: string; disclaimer: string
}
interface Option { id: string; name: string; style: string; html: string }
interface Saved { id: string; name: string; style?: string; html: string; imageDataUrl?: string | null; forName?: string; savedAt?: string }
type ImageKind = 'logo' | 'photo'

const EMPTY: Details = {
  fullName: '', jobTitle: '', company: '', department: '', email: '', phone: '', mobile: '', website: '', address: '',
  tagline: '', pronouns: '', linkedIn: '', twitter: '', instagram: '', gitHub: '', calendarLink: '', disclaimer: '',
}
const MAIN_FIELDS: Array<[keyof Details, string, string]> = [
  ['fullName', 'Full name', 'Jane Smith'], ['jobTitle', 'Job title', 'Head of Design'], ['company', 'Company', 'Acme Ltd'],
  ['email', 'Email', 'jane@acme.com'], ['phone', 'Phone', '+64 9 123 4567'], ['website', 'Website', 'acme.com'],
]
const MORE_FIELDS: Array<[keyof Details, string, string]> = [
  ['mobile', 'Mobile', '+64 21 123 4567'], ['department', 'Department', 'Product'], ['pronouns', 'Pronouns', 'she/her'],
  ['address', 'Address', '1 Queen St, Auckland'], ['tagline', 'Tagline or quote', 'Design that works'],
  ['linkedIn', 'LinkedIn', 'linkedin.com/in/janesmith'], ['twitter', 'X / Twitter', 'x.com/janesmith'],
  ['instagram', 'Instagram', 'instagram.com/acme'], ['gitHub', 'GitHub', 'github.com/janesmith'],
  ['calendarLink', 'Booking link', 'cal.com/jane'],
]
const FEELS = ['Professional', 'Friendly', 'Minimal', 'Bold', 'Elegant', 'Creative']

const ic = (name: string, extra = '') => <i className={`ph ph-${name}${extra ? ` ${extra}` : ''}`} aria-hidden="true" />
const withImage = (html: string, image: string | null | undefined) => html.split('{{IMAGE}}').join(image ?? '')
const docFor = (html: string) => `<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:20px;background:#ffffff">${html}</body></html>`

async function api<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`/api${path}`, { headers: { 'Content-Type': 'application/json' }, ...init })
  if (!res.ok) {
    const text = await res.text()
    let message = text
    try { const j = JSON.parse(text); message = j.error ?? j.detail ?? j.title ?? text } catch { /* plain */ }
    throw new Error(message || `The service answered ${res.status}.`)
  }
  return res.status === 204 ? (undefined as T) : res.json()
}

/** Plain-language version of what went wrong. */
function explain(message: string): string {
  if (/No AI service/i.test(message)) return 'No AI service is set up yet. In Atrium, open Settings and choose one.'
  if (/Failed to fetch|NetworkError|502|504|ECONNREFUSED/i.test(message)) return 'Signature Studio is still starting. Give it a few seconds and try again.'
  return message
}

/** Shrink the picture (photos cropped square) and find its main colours. */
async function readImage(file: File, kind: ImageKind): Promise<{ dataUrl: string; palette: string[] }> {
  const url = URL.createObjectURL(file)
  try {
    const img = await new Promise<HTMLImageElement>((resolve, reject) => {
      const i = new Image(); i.onload = () => resolve(i); i.onerror = () => reject(new Error('That file isn’t a picture.')); i.src = url
    })
    const max = 320
    let sx = 0, sy = 0, sw = img.naturalWidth, sh = img.naturalHeight
    if (kind === 'photo') { const side = Math.min(sw, sh); sx = (sw - side) / 2; sy = (sh - side) / 2; sw = sh = side }
    const scale = Math.min(1, max / Math.max(sw, sh))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(sw * scale); canvas.height = Math.round(sh * scale)
    const g = canvas.getContext('2d')!
    g.drawImage(img, sx, sy, sw, sh, 0, 0, canvas.width, canvas.height)
    const dataUrl = kind === 'photo' ? canvas.toDataURL('image/jpeg', 0.86) : canvas.toDataURL('image/png')
    return { dataUrl, palette: paletteOf(g.getImageData(0, 0, canvas.width, canvas.height).data) }
  } finally {
    URL.revokeObjectURL(url)
  }
}

function paletteOf(px: Uint8ClampedArray): string[] {
  const buckets = new Map<string, { n: number; r: number; g: number; b: number }>()
  for (let i = 0; i < px.length; i += 16) {
    const [r, g, b, a] = [px[i], px[i + 1], px[i + 2], px[i + 3]]
    if (a < 200) continue
    const max = Math.max(r, g, b), min = Math.min(r, g, b)
    const light = (max + min) / 510, sat = max === min ? 0 : (max - min) / (255 - Math.abs(max + min - 255))
    if (light > 0.93 || light < 0.07 || sat < 0.18) continue // skip white, black and greys
    const key = `${r >> 5}-${g >> 5}-${b >> 5}`
    const e = buckets.get(key) ?? { n: 0, r: 0, g: 0, b: 0 }
    e.n++; e.r += r; e.g += g; e.b += b
    buckets.set(key, e)
  }
  const hex = (v: number) => Math.round(v).toString(16).padStart(2, '0')
  return [...buckets.values()].sort((x, y) => y.n - x.n).slice(0, 4).map(e => `#${hex(e.r / e.n)}${hex(e.g / e.n)}${hex(e.b / e.n)}`)
}

async function copySignature(html: string): Promise<void> {
  const div = document.createElement('div'); div.innerHTML = html
  const plain = div.innerText
  if ('ClipboardItem' in window) {
    await navigator.clipboard.write([new ClipboardItem({ 'text/html': new Blob([html], { type: 'text/html' }), 'text/plain': new Blob([plain], { type: 'text/plain' }) })])
  } else {
    await navigator.clipboard.writeText(html)
  }
}

function download(name: string, html: string) {
  const a = document.createElement('a')
  a.href = URL.createObjectURL(new Blob([docFor(html)], { type: 'text/html' }))
  a.download = `${name.replace(/[^\w -]+/g, '').trim() || 'signature'}.html`
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 2000)
}

export default function App() {
  const [tab, setTab] = useState<'create' | 'saved'>('create')
  const [saved, setSaved] = useState<Saved[]>([])
  const [aiReady, setAiReady] = useState<boolean | null>(null)
  const [toast, setToast] = useState<{ text: string; err?: boolean } | null>(null)
  const say = (text: string, err = false) => { setToast({ text, err }); window.setTimeout(() => setToast(null), 3500) }

  const loadSaved = () => api<Saved[]>('/shortlist').then(setSaved).catch(() => {})
  useEffect(() => {
    void loadSaved()
    api<{ aiReady: boolean }>('/status').then(s => setAiReady(s.aiReady)).catch(() => setAiReady(null))
  }, [])

  return (
    <div className="shell">
      <header className="head">
        <div className="brand"><span className="brand-icon">{ic('signature')}</span><span>Signature Studio</span></div>
        <nav className="tabs" role="tablist">
          <button role="tab" className={tab === 'create' ? 'active' : ''} onClick={() => setTab('create')}>{ic('magic-wand')} Create</button>
          <button role="tab" className={tab === 'saved' ? 'active' : ''} onClick={() => setTab('saved')}>{ic('bookmark-simple')} Saved <b>{saved.length}</b></button>
        </nav>
      </header>
      <main className="main">
        {aiReady === false && (
          <div className="banner warn">{ic('warning-circle')}<span><b>No AI service is set up yet.</b> In Atrium, open Settings and choose Claude, OpenAI, Azure OpenAI or Ollama.</span></div>
        )}
        {tab === 'create'
          ? <Create saved={saved} onSaved={loadSaved} say={say} />
          : <SavedList saved={saved} onChange={loadSaved} say={say} onCreate={() => setTab('create')} />}
      </main>
      {toast && <div className={`toast${toast.err ? ' err' : ''}`} role="status">{ic(toast.err ? 'warning-circle' : 'check-circle')} {toast.text}</div>}
    </div>
  )
}

function Create({ saved, onSaved, say }: { saved: Saved[]; onSaved: () => void; say: (t: string, err?: boolean) => void }) {
  const [details, setDetails] = useState<Details>(() => ({ ...EMPTY, ...JSON.parse(localStorage.getItem('sig.details') || '{}') }))
  const [more, setMore] = useState(false)
  const [kind, setKind] = useState<ImageKind>(() => (localStorage.getItem('sig.kind') as ImageKind) || 'logo')
  const [image, setImage] = useState<string | null>(() => localStorage.getItem('sig.image'))
  const [palette, setPalette] = useState<string[]>(() => JSON.parse(localStorage.getItem('sig.palette') || '[]'))
  const [feel, setFeel] = useState(() => localStorage.getItem('sig.feel') || 'Professional')
  const [options, setOptions] = useState<Option[]>([])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const fileInput = useRef<HTMLInputElement>(null)
  const results = useRef<HTMLDivElement>(null)

  // Remember what was typed, so the next visit starts where this one left off.
  useEffect(() => { localStorage.setItem('sig.details', JSON.stringify(details)) }, [details])
  useEffect(() => { localStorage.setItem('sig.kind', kind); localStorage.setItem('sig.feel', feel); localStorage.setItem('sig.palette', JSON.stringify(palette)) }, [kind, feel, palette])
  useEffect(() => { try { if (image) localStorage.setItem('sig.image', image); else localStorage.removeItem('sig.image') } catch { /* too big to remember */ } }, [image])

  const savedHtml = useMemo(() => new Set(saved.map(s => s.html)), [saved])
  const set = (k: keyof Details) => (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setDetails(d => ({ ...d, [k]: e.target.value }))

  async function pick(file: File | undefined) {
    if (!file) return
    try {
      const r = await readImage(file, kind)
      setImage(r.dataUrl); setPalette(r.palette)
    } catch (e) { say(e instanceof Error ? e.message : String(e), true) }
  }

  async function generate(again: boolean) {
    if (!details.fullName.trim()) { setError('Add your name first.'); return }
    setBusy(true); setError(null)
    if (!again) setOptions([])
    try {
      const { options: fresh } = await api<{ options: Option[] }>('/signatures/generate', {
        method: 'POST',
        body: JSON.stringify({
          details, imageKind: image ? kind : null, palette, feel, count: 10,
          avoid: again ? options.map(o => `${o.name} (${o.style})`) : [],
        }),
      })
      setOptions(cur => (again ? [...cur, ...fresh] : fresh))
      if (!again) window.setTimeout(() => results.current?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 50)
    } catch (e) {
      setError(explain(e instanceof Error ? e.message : String(e)))
    } finally { setBusy(false) }
  }

  async function shortlist(o: Option) {
    const existing = saved.find(s => s.html === o.html)
    try {
      if (existing) { await api(`/shortlist/${existing.id}`, { method: 'DELETE' }); say('Removed from Saved.') }
      else { await api('/shortlist', { method: 'POST', body: JSON.stringify({ name: o.name, style: o.style, html: o.html, imageDataUrl: image, forName: details.fullName }) }); say('Shortlisted — it’s in Saved.') }
      onSaved()
    } catch (e) { say(explain(e instanceof Error ? e.message : String(e)), true) }
  }

  return (
    <>
      <div className="intro">
        <h1>Design your email signature</h1>
        <p>Fill in what should appear, add your logo or photo, and the AI designs ten options in your colours. Shortlist the ones you like — they’re kept in Saved.</p>
      </div>

      <div className="card form">
        <div className="form-grid">
          <div className="fields">
            {MAIN_FIELDS.map(([k, label, ph]) => (
              <label key={k} className="field"><span>{label}{k === 'fullName' && <em> *</em>}</span><input value={details[k]} placeholder={ph} onChange={set(k)} /></label>
            ))}
            {more && MORE_FIELDS.map(([k, label, ph]) => (
              <label key={k} className="field"><span>{label}</span><input value={details[k]} placeholder={ph} onChange={set(k)} /></label>
            ))}
            {more && <label className="field wide"><span>Legal line or disclaimer</span><textarea rows={2} value={details.disclaimer} onChange={set('disclaimer')} placeholder="Optional small print" /></label>}
            <button type="button" className="link wide" onClick={() => setMore(m => !m)}>{ic(more ? 'caret-up' : 'caret-down')} {more ? 'Fewer details' : 'More details — mobile, address, social links, tagline…'}</button>
          </div>

          <div className="side">
            <div className="image-box">
              <div className="seg" role="radiogroup" aria-label="Picture type">
                {(['logo', 'photo'] as ImageKind[]).map(k => (
                  <button key={k} type="button" role="radio" aria-checked={kind === k} className={kind === k ? 'on' : ''} onClick={() => setKind(k)}>{ic(k === 'logo' ? 'buildings' : 'user-circle')} {k === 'logo' ? 'Company logo' : 'My photo'}</button>
                ))}
              </div>
              <div className={`drop${image ? ' has' : ''}`} onDragOver={e => e.preventDefault()} onDrop={e => { e.preventDefault(); void pick(e.dataTransfer.files[0]) }}>
                {image
                  ? <img src={image} alt="" className={kind === 'photo' ? 'round' : ''} />
                  : <span className="featured">{ic('image')}</span>}
                <div className="drop-actions">
                  <button type="button" className="btn neutral" onClick={() => fileInput.current?.click()}>{ic('upload-simple')} {image ? 'Change' : 'Upload picture'}</button>
                  {image && <button type="button" className="btn neutral icon" title="Remove picture" onClick={() => { setImage(null); setPalette([]) }}>{ic('trash')}</button>}
                </div>
                <input ref={fileInput} type="file" accept="image/*" hidden onChange={e => { void pick(e.target.files?.[0]); e.target.value = '' }} />
              </div>
              {palette.length > 0 && (
                <div className="palette"><span>Colours found</span>{palette.map(c => <i key={c} style={{ background: c }} title={c} />)}</div>
              )}
            </div>
            <div className="feel">
              <span>Feel</span>
              <div className="chips">{FEELS.map(f => <button key={f} type="button" className={feel === f ? 'on' : ''} onClick={() => setFeel(f)}>{f}</button>)}</div>
            </div>
          </div>
        </div>
        <div className="run">
          <button className="btn primary lg" type="button" disabled={busy} onClick={() => generate(false)}>
            {busy && !options.length ? ic('circle-notch', 'spin') : ic('magic-wand')} {busy && !options.length ? 'Designing 10 signatures…' : options.length ? 'Start over with 10 new designs' : 'Design 10 signatures'}
          </button>
          {busy && <span className="hint">This usually takes 20–60 seconds.</span>}
        </div>
        {error && <div className="banner bad">{ic('warning-circle')}<span>{error}</span></div>}
      </div>

      <div ref={results}>
        {(options.length > 0 || (busy && !options.length)) && (
          <div className="results-head">
            <h2>{options.length ? `${options.length} designs` : 'Designing…'}</h2>
            <p>Shortlist ({ic('star')}) the ones you like — they’re saved in <b>Saved</b>.</p>
          </div>
        )}
        <div className="grid">
          {options.map(o => (
            <SignatureCard key={o.id} title={o.name} subtitle={o.style} html={withImage(o.html, image)}
              actions={<>
                <button type="button" className={`btn ${savedHtml.has(o.html) ? 'primary' : 'neutral'}`} onClick={() => shortlist(o)}>
                  <i className={savedHtml.has(o.html) ? 'ph-fill ph-star' : 'ph ph-star'} aria-hidden="true" /> {savedHtml.has(o.html) ? 'Shortlisted' : 'Shortlist'}
                </button>
                <button type="button" className="btn neutral" onClick={() => copySignature(withImage(o.html, image)).then(() => say('Copied — paste it into your email settings.'), () => say('Couldn’t copy. Try Download instead.', true))}>{ic('copy')} Copy</button>
              </>} />
          ))}
          {busy && Array.from({ length: options.length ? 4 : 6 }).map((_, i) => <div key={`s${i}`} className="sig-card skeleton"><div /></div>)}
        </div>
        {options.length > 0 && (
          <div className="more">
            <button className="btn neutral lg" type="button" disabled={busy} onClick={() => generate(true)}>{busy ? ic('circle-notch', 'spin') : ic('plus')} {busy ? 'Designing 10 more…' : 'Generate 10 more'}</button>
          </div>
        )}
      </div>
    </>
  )
}

function SavedList({ saved, onChange, say, onCreate }: { saved: Saved[]; onChange: () => void; say: (t: string, err?: boolean) => void; onCreate: () => void }) {
  if (!saved.length) {
    return (
      <div className="empty">
        <span className="featured lg">{ic('bookmark-simple')}</span>
        <h2>Nothing saved yet</h2>
        <p>Shortlist designs you like on the Create page and they’ll be kept here.</p>
        <button className="btn primary" onClick={onCreate}>{ic('magic-wand')} Design signatures</button>
      </div>
    )
  }
  const remove = async (s: Saved) => {
    try { await api(`/shortlist/${s.id}`, { method: 'DELETE' }); onChange(); say('Removed.') } catch (e) { say(e instanceof Error ? e.message : String(e), true) }
  }
  return (
    <>
      <div className="intro">
        <h1>Saved signatures</h1>
        <p>Copy one and paste it into your email program’s signature settings, or download it as a file.</p>
      </div>
      <div className="grid">
        {saved.map(s => {
          const html = withImage(s.html, s.imageDataUrl)
          return (
            <SignatureCard key={s.id} title={s.name} subtitle={[s.forName, s.savedAt && new Date(s.savedAt).toLocaleDateString()].filter(Boolean).join(' · ')} html={html}
              actions={<>
                <button type="button" className="btn primary" onClick={() => copySignature(html).then(() => say('Copied — paste it into your email settings.'), () => say('Couldn’t copy. Try Download instead.', true))}>{ic('copy')} Copy</button>
                <button type="button" className="btn neutral" onClick={() => download(s.name, html)}>{ic('download-simple')} Download</button>
                <button type="button" className="btn neutral icon" title="Remove from Saved" onClick={() => remove(s)}>{ic('trash')}</button>
              </>} />
          )
        })}
      </div>
    </>
  )
}

/** A live preview in a sandboxed frame (no scripts can run), sized to its content. */
function SignatureCard({ title, subtitle, html, actions }: { title: string; subtitle?: string; html: string; actions: React.ReactNode }) {
  const frame = useRef<HTMLIFrameElement>(null)
  const [height, setHeight] = useState(180)
  const fit = () => {
    const doc = frame.current?.contentDocument
    if (doc?.body) setHeight(Math.min(560, Math.max(110, doc.documentElement.scrollHeight + 2)))
  }
  return (
    <article className="sig-card">
      <iframe ref={frame} title={title} sandbox="allow-same-origin" srcDoc={docFor(html)} style={{ height }} scrolling="no"
        onLoad={() => {
          fit()
          // Measure again once the logo or photo has drawn.
          frame.current?.contentDocument?.querySelectorAll('img').forEach(img => { if (!img.complete) img.addEventListener('load', fit) })
          window.setTimeout(fit, 400)
        }} />
      <div className="sig-meta">
        <div className="sig-text"><b>{title}</b>{subtitle && <span>{subtitle}</span>}</div>
        <div className="sig-actions">{actions}</div>
      </div>
    </article>
  )
}
