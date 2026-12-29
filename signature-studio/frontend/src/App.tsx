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
interface Card { id: string; name: string; style: string; front: string; back?: string | null; size: 'us' | 'eu' }
interface Saved { id: string; name: string; style?: string; html: string; imageDataUrl?: string | null; forName?: string; savedAt?: string; kind?: 'signature' | 'card'; back?: string | null; size?: 'us' | 'eu' }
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

/** A design to copy: shrunk to at most 1400 px (plenty for the AI to read the layout), as JPEG. */
async function readReference(file: File): Promise<string> {
  const url = URL.createObjectURL(file)
  try {
    const img = await new Promise<HTMLImageElement>((resolve, reject) => {
      const i = new Image(); i.onload = () => resolve(i); i.onerror = () => reject(new Error('That file isn’t a picture.')); i.src = url
    })
    const scale = Math.min(1, 1400 / Math.max(img.naturalWidth, img.naturalHeight))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(img.naturalWidth * scale); canvas.height = Math.round(img.naturalHeight * scale)
    const g = canvas.getContext('2d')!
    g.fillStyle = '#ffffff'; g.fillRect(0, 0, canvas.width, canvas.height)
    g.drawImage(img, 0, 0, canvas.width, canvas.height)
    return canvas.toDataURL('image/jpeg', 0.88)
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
  // DOMParser makes an inert document: unlike innerHTML on this page, nothing in it loads or runs.
  const plain = new DOMParser().parseFromString(html, 'text/html').body.innerText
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

type Mode = 'signature' | 'card'
type CardSize = 'us' | 'eu'
const CARD_PX: Record<CardSize, [number, number]> = { us: [1050, 600], eu: [1004, 650] }
const CARD_PRINT: Record<CardSize, string> = { us: '3.5in 2in', eu: '85mm 55mm' }

function Create({ saved, onSaved, say }: { saved: Saved[]; onSaved: () => void; say: (t: string, err?: boolean) => void }) {
  const [mode, setMode] = useState<Mode>(() => (localStorage.getItem('sig.mode') as Mode) || 'signature')
  const [details, setDetails] = useState<Details>(() => ({ ...EMPTY, ...JSON.parse(localStorage.getItem('sig.details') || '{}') }))
  const [more, setMore] = useState(false)
  const [kind, setKind] = useState<ImageKind>(() => (localStorage.getItem('sig.kind') as ImageKind) || 'logo')
  const [image, setImage] = useState<string | null>(() => localStorage.getItem('sig.image'))
  const [palette, setPalette] = useState<string[]>(() => JSON.parse(localStorage.getItem('sig.palette') || '[]'))
  const [feel, setFeel] = useState(() => localStorage.getItem('sig.feel') || 'Professional')
  const [cardSize, setCardSize] = useState<CardSize>(() => (localStorage.getItem('sig.cardSize') as CardSize) || 'us')
  const [options, setOptions] = useState<Option[]>([])
  const [cards, setCards] = useState<Card[]>([])
  // A signature or card the person likes, whose format the AI copies (one per mode).
  const [refs, setRefs] = useState<Record<Mode, string | null>>({ signature: null, card: null })
  const refInput = useRef<HTMLInputElement>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const fileInput = useRef<HTMLInputElement>(null)
  const results = useRef<HTMLDivElement>(null)

  // Remember what was typed, so the next visit starts where this one left off.
  useEffect(() => { localStorage.setItem('sig.details', JSON.stringify(details)) }, [details])
  useEffect(() => {
    localStorage.setItem('sig.kind', kind); localStorage.setItem('sig.feel', feel); localStorage.setItem('sig.palette', JSON.stringify(palette))
    localStorage.setItem('sig.mode', mode); localStorage.setItem('sig.cardSize', cardSize)
  }, [kind, feel, palette, mode, cardSize])
  useEffect(() => { try { if (image) localStorage.setItem('sig.image', image); else localStorage.removeItem('sig.image') } catch { /* too big to remember */ } }, [image])

  const savedHtml = useMemo(() => new Set(saved.map(s => s.html)), [saved])
  const set = (k: keyof Details) => (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setDetails(d => ({ ...d, [k]: e.target.value }))
  const isCard = mode === 'card'
  const reference = refs[mode]
  async function pickReference(file: File | undefined) {
    if (!file) return
    try { const r = await readReference(file); setRefs(cur => ({ ...cur, [mode]: r })) } catch (e) { say(e instanceof Error ? e.message : String(e), true) }
  }
  const count = isCard ? cards.length : options.length
  const noun = isCard ? 'business cards' : 'signatures'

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
    const seen = (isCard ? cards : options).map(o => `${o.name} (${o.style})`)
    const body = JSON.stringify({ details, imageKind: image ? kind : null, palette, feel, count: 10, avoid: again ? seen : [], size: cardSize, reference })
    if (!again) { if (isCard) setCards([]); else setOptions([]) }
    try {
      if (isCard) {
        const { options: fresh } = await api<{ options: Card[] }>('/cards/generate', { method: 'POST', body })
        setCards(cur => (again ? [...cur, ...fresh] : fresh))
      } else {
        const { options: fresh } = await api<{ options: Option[] }>('/signatures/generate', { method: 'POST', body })
        setOptions(cur => (again ? [...cur, ...fresh] : fresh))
      }
      if (!again) window.setTimeout(() => results.current?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 50)
    } catch (e) {
      setError(explain(e instanceof Error ? e.message : String(e)))
    } finally { setBusy(false) }
  }

  async function toggleSaved(html: string, entry: Record<string, unknown>) {
    const existing = saved.find(s => s.html === html)
    try {
      if (existing) { await api(`/shortlist/${existing.id}`, { method: 'DELETE' }); say('Removed from Saved.') }
      else { await api('/shortlist', { method: 'POST', body: JSON.stringify({ ...entry, imageDataUrl: image, forName: details.fullName }) }); say('Shortlisted — it’s in Saved.') }
      onSaved()
    } catch (e) { say(explain(e instanceof Error ? e.message : String(e)), true) }
  }

  const star = (html: string) => (
    <><i className={savedHtml.has(html) ? 'ph-fill ph-star' : 'ph ph-star'} aria-hidden="true" /> {savedHtml.has(html) ? 'Shortlisted' : 'Shortlist'}</>
  )

  return (
    <>
      <div className="intro">
        <h1>{isCard ? 'Design your business card' : 'Design your email signature'}</h1>
        <p>{isCard
          ? 'Fill in what should appear, add your logo or photo, and the AI designs ten print-ready cards, front and back, in your colours. Shortlist the ones you like — they’re kept in Saved.'
          : 'Fill in what should appear, add your logo or photo, and the AI designs ten options in your colours. Shortlist the ones you like — they’re kept in Saved.'}</p>
      </div>

      <div className="mode seg" role="radiogroup" aria-label="What to design">
        <button type="button" role="radio" aria-checked={!isCard} className={!isCard ? 'on' : ''} onClick={() => setMode('signature')}>{ic('envelope-simple')} Email signature</button>
        <button type="button" role="radio" aria-checked={isCard} className={isCard ? 'on' : ''} onClick={() => setMode('card')}>{ic('identification-card')} Business card</button>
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
            <div className="ref-box">
              <span className="ref-title">{isCard ? 'Copy a card you like' : 'Copy a signature you like'} <em>optional</em></span>
              {reference ? (
                <div className="ref-has">
                  <img src={reference} alt="The design to copy" />
                  <div>
                    <p>The first five designs copy this format closely; the next five vary it. Only the layout and style are copied — your details replace everything written on it.</p>
                    <div className="drop-actions">
                      <button type="button" className="btn neutral" onClick={() => refInput.current?.click()}>{ic('swap')} Change</button>
                      <button type="button" className="btn neutral icon" title="Don’t copy a design" onClick={() => setRefs(cur => ({ ...cur, [mode]: null }))}>{ic('x')}</button>
                    </div>
                  </div>
                </div>
              ) : (
                <div className="ref-drop" onDragOver={e => e.preventDefault()} onDrop={e => { e.preventDefault(); void pickReference(e.dataTransfer.files[0]) }}>
                  <p>{isCard ? 'A photo or scan of a business card' : 'A screenshot of an email signature'} — the AI copies its format with your details.</p>
                  <button type="button" className="btn neutral" onClick={() => refInput.current?.click()}>{ic('copy-simple')} Upload a design</button>
                </div>
              )}
              <input ref={refInput} type="file" accept="image/*" hidden onChange={e => { void pickReference(e.target.files?.[0]); e.target.value = '' }} />
            </div>
            {isCard && (
              <div className="feel">
                <span>Card size</span>
                <div className="chips">
                  <button type="button" className={cardSize === 'us' ? 'on' : ''} onClick={() => setCardSize('us')}>3.5 × 2 in (US)</button>
                  <button type="button" className={cardSize === 'eu' ? 'on' : ''} onClick={() => setCardSize('eu')}>85 × 55 mm (Europe)</button>
                </div>
              </div>
            )}
            <div className="feel">
              <span>Feel{reference ? <small> — used for the variations</small> : null}</span>
              <div className="chips">{FEELS.map(f => <button key={f} type="button" className={feel === f ? 'on' : ''} onClick={() => setFeel(f)}>{f}</button>)}</div>
            </div>
          </div>
        </div>
        <div className="run">
          <button className="btn primary lg" type="button" disabled={busy} onClick={() => generate(false)}>
            {busy && !count ? ic('circle-notch', 'spin') : ic('magic-wand')} {busy && !count ? `Designing 10 ${noun}…` : count ? 'Start over with 10 new designs' : `Design 10 ${noun}`}
          </button>
          {busy && <span className="hint">{isCard ? 'Cards take a little longer — usually 30–90 seconds.' : 'This usually takes 20–60 seconds.'}</span>}
        </div>
        {error && <div className="banner bad">{ic('warning-circle')}<span>{error}</span></div>}
      </div>

      <div ref={results}>
        {(count > 0 || busy) && (
          <div className="results-head">
            <h2>{count ? `${count} ${isCard ? 'card designs' : 'designs'}` : 'Designing…'}</h2>
            <p>Shortlist ({ic('star')}) the ones you like — they’re saved in <b>Saved</b>.</p>
          </div>
        )}
        <div className={`grid${isCard ? ' cards' : ''}`}>
          {!isCard && options.map(o => (
            <SignatureCard key={o.id} title={o.name} subtitle={o.style} html={withImage(o.html, image)}
              actions={<>
                <button type="button" className={`btn ${savedHtml.has(o.html) ? 'primary' : 'neutral'}`} onClick={() => toggleSaved(o.html, { kind: 'signature', name: o.name, style: o.style, html: o.html })}>{star(o.html)}</button>
                <button type="button" className="btn neutral" onClick={() => copySignature(withImage(o.html, image)).then(() => say('Copied — paste it into your email settings.'), () => say('Couldn’t copy. Try Download instead.', true))}>{ic('copy')} Copy</button>
              </>} />
          ))}
          {isCard && cards.map(c => (
            <BusinessCard key={c.id} title={c.name} subtitle={c.style} front={c.front} back={c.back} image={image}
              actions={<>
                <button type="button" className={`btn ${savedHtml.has(c.front) ? 'primary' : 'neutral'}`} onClick={() => toggleSaved(c.front, { kind: 'card', name: c.name, style: c.style, html: c.front, back: c.back, size: c.size })}>{star(c.front)}</button>
                <CardDownloads name={c.name} front={c.front} back={c.back} image={image} size={c.size} say={say} />
              </>} />
          ))}
          {busy && Array.from({ length: count ? 4 : 6 }).map((_, i) => <div key={`s${i}`} className="sig-card skeleton"><div /></div>)}
        </div>
        {count > 0 && (
          <div className="more">
            <button className="btn neutral lg" type="button" disabled={busy} onClick={() => generate(true)}>{busy ? ic('circle-notch', 'spin') : ic('plus')} {busy ? 'Designing 10 more…' : 'Generate 10 more'}</button>
          </div>
        )}
      </div>
    </>
  )
}

function SavedList({ saved, onChange, say, onCreate }: { saved: Saved[]; onChange: () => void; say: (t: string, err?: boolean) => void; onCreate: () => void }) {
  const [show, setShow] = useState<'all' | 'signature' | 'card'>('all')
  if (!saved.length) {
    return (
      <div className="empty">
        <span className="featured lg">{ic('bookmark-simple')}</span>
        <h2>Nothing saved yet</h2>
        <p>Shortlist signatures and business cards you like on the Create page and they’ll be kept here.</p>
        <button className="btn primary" onClick={onCreate}>{ic('magic-wand')} Start designing</button>
      </div>
    )
  }
  const kindOf = (s: Saved) => (s.kind === 'card' ? 'card' : 'signature')
  const shown = saved.filter(s => show === 'all' || kindOf(s) === show)
  const remove = async (s: Saved) => {
    try { await api(`/shortlist/${s.id}`, { method: 'DELETE' }); onChange(); say('Removed.') } catch (e) { say(e instanceof Error ? e.message : String(e), true) }
  }
  const n = (k: 'signature' | 'card') => saved.filter(s => kindOf(s) === k).length
  return (
    <>
      <div className="intro">
        <h1>Saved designs</h1>
        <p>Copy a signature into your email program’s settings, or print and download your business cards.</p>
      </div>
      <div className="filters" role="tablist">
        {([['all', 'All', saved.length], ['signature', 'Signatures', n('signature')], ['card', 'Business cards', n('card')]] as const).map(([k, label, c]) => (
          <button key={k} role="tab" className={show === k ? 'active' : ''} onClick={() => setShow(k)}>{label} <b>{c}</b></button>
        ))}
      </div>
      <div className="grid">
        {shown.map(s => {
          const subtitle = [s.forName, s.savedAt && new Date(s.savedAt).toLocaleDateString()].filter(Boolean).join(' · ')
          const removeBtn = <button type="button" className="btn neutral icon" title="Remove from Saved" onClick={() => remove(s)}>{ic('trash')}</button>
          if (kindOf(s) === 'card') {
            return (
              <BusinessCard key={s.id} title={s.name} subtitle={subtitle} front={s.html} back={s.back} image={s.imageDataUrl}
                actions={<><CardDownloads name={s.name} front={s.html} back={s.back} image={s.imageDataUrl} size={s.size === 'eu' ? 'eu' : 'us'} say={say} svg />{removeBtn}</>} />
            )
          }
          const html = withImage(s.html, s.imageDataUrl)
          return (
            <SignatureCard key={s.id} title={s.name} subtitle={subtitle} html={html}
              actions={<>
                <button type="button" className="btn primary" onClick={() => copySignature(html).then(() => say('Copied — paste it into your email settings.'), () => say('Couldn’t copy. Try Download instead.', true))}>{ic('copy')} Copy</button>
                <button type="button" className="btn neutral" onClick={() => download(s.name, html)}>{ic('download-simple')} Download</button>
                {removeBtn}
              </>} />
          )
        })}
      </div>
    </>
  )
}

// ── Business cards ─────────────────────────────────────────────────────────
// Cards are SVG at 300 dpi. They're shown as images (nothing inside an SVG
// image can run), and can be saved as PNG or SVG, or printed at true size.

const svgUrl = (svg: string, image: string | null | undefined) =>
  `data:image/svg+xml;charset=utf-8,${encodeURIComponent(withImage(svg, image))}`

const fileBase = (name: string) => name.replace(/[^\w -]+/g, '').trim() || 'business-card'

function saveBlob(blob: Blob, filename: string) {
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = filename
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 2000)
}

async function svgToPng(svg: string, image: string | null | undefined, size: CardSize): Promise<Blob> {
  const [w, h] = CARD_PX[size]
  const img = await new Promise<HTMLImageElement>((resolve, reject) => {
    const i = new Image(); i.onload = () => resolve(i); i.onerror = () => reject(new Error('Couldn’t draw this card.')); i.src = svgUrl(svg, image)
  })
  const canvas = document.createElement('canvas')
  canvas.width = w; canvas.height = h
  const g = canvas.getContext('2d')!
  g.fillStyle = '#ffffff'; g.fillRect(0, 0, w, h)
  g.drawImage(img, 0, 0, w, h)
  return new Promise((resolve, reject) => canvas.toBlob(b => (b ? resolve(b) : reject(new Error('Couldn’t make the PNG.'))), 'image/png'))
}

/** Print both sides at true card size (the print dialog can also save a PDF). */
function printCard(front: string, back: string | null | undefined, image: string | null | undefined, size: CardSize) {
  const page = (svg: string) => `<div class="page"><img src="${svgUrl(svg, image)}"></div>`
  const frame = document.createElement('iframe')
  frame.style.cssText = 'position:fixed;right:0;bottom:0;width:0;height:0;border:0'
  frame.srcdoc = `<!doctype html><html><head><style>
    @page { size: ${CARD_PRINT[size]}; margin: 0 }
    html, body { margin: 0 }
    .page { width: ${size === 'us' ? '3.5in' : '85mm'}; height: ${size === 'us' ? '2in' : '55mm'}; page-break-after: always; overflow: hidden }
    .page img { width: 100%; height: 100%; display: block }
  </style></head><body>${page(front)}${back ? page(back) : ''}</body></html>`
  frame.onload = () => {
    const imgs = [...(frame.contentDocument?.images ?? [])]
    Promise.all(imgs.map(i => (i.complete ? null : new Promise(r => { i.onload = r; i.onerror = r })))).then(() => {
      frame.contentWindow?.focus(); frame.contentWindow?.print()
      setTimeout(() => frame.remove(), 60000)
    })
  }
  document.body.append(frame)
}

function CardDownloads({ name, front, back, image, size, say, svg }: {
  name: string; front: string; back?: string | null; image?: string | null; size: CardSize; say: (t: string, err?: boolean) => void; svg?: boolean
}) {
  const png = async () => {
    try {
      saveBlob(await svgToPng(front, image, size), `${fileBase(name)} - front.png`)
      if (back) saveBlob(await svgToPng(back, image, size), `${fileBase(name)} - back.png`)
      say(back ? 'Saved front and back as PNG (300 dpi).' : 'Saved as PNG (300 dpi).')
    } catch (e) { say(e instanceof Error ? e.message : String(e), true) }
  }
  const svgFiles = () => {
    saveBlob(new Blob([withImage(front, image)], { type: 'image/svg+xml' }), `${fileBase(name)} - front.svg`)
    if (back) saveBlob(new Blob([withImage(back, image)], { type: 'image/svg+xml' }), `${fileBase(name)} - back.svg`)
  }
  return (
    <>
      <button type="button" className="btn neutral" onClick={png}>{ic('download-simple')} PNG</button>
      {svg && <button type="button" className="btn neutral" onClick={svgFiles}>{ic('file-svg')} SVG</button>}
      <button type="button" className="btn neutral" onClick={() => printCard(front, back, image, size)}>{ic('printer')} Print</button>
    </>
  )
}

function BusinessCard({ title, subtitle, front, back, image, actions }: {
  title: string; subtitle?: string; front: string; back?: string | null; image?: string | null; actions: React.ReactNode
}) {
  return (
    <article className="sig-card biz">
      <div className="biz-sides">
        <figure><img src={svgUrl(front, image)} alt={`${title} — front`} /><figcaption>Front</figcaption></figure>
        {back && <figure><img src={svgUrl(back, image)} alt={`${title} — back`} /><figcaption>Back</figcaption></figure>}
      </div>
      <div className="sig-meta">
        <div className="sig-text"><b>{title}</b>{subtitle && <span>{subtitle}</span>}</div>
        <div className="sig-actions">{actions}</div>
      </div>
    </article>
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
