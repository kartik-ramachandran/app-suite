import { useEffect, useMemo, useRef, useState } from 'react'
import { GROUPS, TOOLS, type Field, type Tool } from './tools'

// PDF Services: pick a tool, add files, get the result. Everything is done by
// the PDF service on this computer (backend/PdfAI.API, reached through /api),
// so documents never leave it.

interface FormField { name: string; type: string; value: string | null; readOnly: boolean }
type Result =
  | { kind: 'file'; url: string; name: string; size: number; note?: string }
  | { kind: 'error'; text: string; fix?: { label: string; url: string } }

const ic = (name: string, extra = '') => <i className={`ph ph-${name}${extra ? ` ${extra}` : ''}`} aria-hidden="true" />

const formatSize = (bytes: number) =>
  bytes < 1024 ? `${bytes} B` : bytes < 1024 ** 2 ? `${(bytes / 1024).toFixed(0)} KB` : `${(bytes / 1024 ** 2).toFixed(1)} MB`

/** The service's error, said plainly, with a fix when a program is missing. */
function explain(raw: string, tool: Tool): Extract<Result, { kind: 'error' }> {
  if (/tesseract/i.test(raw) || (tool.needs === 'ocr' && /not installed|could not be started/i.test(raw))) {
    return { kind: 'error', text: 'Reading scans needs Tesseract OCR, a free program, installed on this computer.', fix: { label: 'Get Tesseract OCR', url: 'https://github.com/UB-Mannheim/tesseract/wiki' } }
  }
  if (/libreoffice|soffice|microsoft (word|excel|powerpoint)/i.test(raw)) {
    return { kind: 'error', text: 'Word, Excel and PowerPoint files need LibreOffice (free) or Microsoft Office on this computer.', fix: { label: 'Get LibreOffice', url: 'https://www.libreoffice.org/download/download-libreoffice/' } }
  }
  if (/Failed loading language|tessdata/i.test(raw)) {
    return { kind: 'error', text: 'That language isn’t set up for reading scans on this computer yet.', fix: { label: 'Add languages to Tesseract', url: 'https://github.com/UB-Mannheim/tesseract/wiki' } }
  }
  if (/qpdf/i.test(raw)) {
    return { kind: 'error', text: 'This needs qpdf, a free program, installed on this computer.', fix: { label: 'Get qpdf', url: 'https://github.com/qpdf/qpdf/releases' } }
  }
  if (/password/i.test(raw)) return { kind: 'error', text: 'That password didn’t work. Check it and try again.' }
  if (/no form fields/i.test(raw)) return { kind: 'error', text: 'This PDF has no form to fill in.' }
  if (/Failed to fetch|NetworkError|ECONNREFUSED|502|504/i.test(raw)) return { kind: 'error', text: 'The PDF service isn’t answering yet. Give it a few seconds and try again.' }
  return { kind: 'error', text: raw || 'Something went wrong. Try again with another file.' }
}

async function call(route: string, body: FormData): Promise<Response> {
  const res = await fetch(`/api/pdf/${route}`, { method: 'POST', body })
  if (!res.ok) {
    const text = await res.text()
    let message = text
    try { message = JSON.parse(text).error ?? JSON.parse(text).title ?? text } catch { /* plain text */ }
    throw new Error(message || `The service answered ${res.status}.`)
  }
  return res
}

function fileName(res: Response, fallback: string): string {
  const cd = res.headers.get('content-disposition') ?? ''
  const star = cd.match(/filename\*=UTF-8''([^;]+)/i)
  if (star) return decodeURIComponent(star[1])
  const plain = cd.match(/filename="?([^";]+)"?/i)
  return plain ? plain[1] : fallback
}

export default function App() {
  const [toolId, setToolId] = useState<string | null>(() => new URLSearchParams(location.search).get('tool'))
  const tool = TOOLS.find(t => t.id === toolId) ?? null
  const [query, setQuery] = useState('')
  const [online, setOnline] = useState<boolean | null>(null)

  // Is the service up? (The launcher starts it alongside these screens.)
  useEffect(() => {
    let stop = false
    const check = async () => {
      try { const r = await fetch('/api/settings/default'); if (!stop) setOnline(r.status < 500) } catch { if (!stop) setOnline(false) }
    }
    void check()
    const t = setInterval(check, 8000)
    return () => { stop = true; clearInterval(t) }
  }, [])

  const open = (id: string | null) => {
    setToolId(id)
    const url = new URL(location.href)
    if (id) url.searchParams.set('tool', id); else url.searchParams.delete('tool')
    history.pushState(null, '', url)
    window.scrollTo(0, 0)
  }
  useEffect(() => {
    const onPop = () => setToolId(new URLSearchParams(location.search).get('tool'))
    window.addEventListener('popstate', onPop)
    return () => window.removeEventListener('popstate', onPop)
  }, [])

  return (
    <div className="shell">
      <header className="head">
        <button className="brand" type="button" onClick={() => open(null)}>
          <span className="brand-icon">{ic('file-pdf')}</span>
          <span>PDF Services</span>
        </button>
        <span className={`status ${online ? 'ok' : online === false ? 'bad' : ''}`}>
          <span className="dot" />{online ? 'Ready' : online === false ? 'Starting the PDF service…' : 'Checking…'}
        </span>
      </header>
      <main className="main">
        {tool ? <ToolView key={tool.id} tool={tool} onBack={() => open(null)} /> : <Catalog query={query} setQuery={setQuery} onOpen={open} />}
      </main>
    </div>
  )
}

function Catalog({ query, setQuery, onOpen }: { query: string; setQuery: (q: string) => void; onOpen: (id: string) => void }) {
  const q = query.trim().toLowerCase()
  const shown = TOOLS.filter(t => !q || `${t.title} ${t.blurb}`.toLowerCase().includes(q))
  return (
    <>
      <div className="intro">
        <div>
          <h1>PDF tools</h1>
          <p>Convert, combine, protect and read your documents. Everything happens on this computer — your files aren’t uploaded anywhere.</p>
        </div>
        <label className="search">
          {ic('magnifying-glass')}
          <input type="search" placeholder="Find a tool…" value={query} onChange={e => setQuery(e.target.value)} autoFocus />
        </label>
      </div>
      {GROUPS.map(g => {
        const tools = shown.filter(t => t.group === g.id)
        if (!tools.length) return null
        return (
          <section key={g.id} className="group">
            <div className="group-head">
              <h2>{g.title}</h2>
              <p>{g.caption}</p>
            </div>
            <div className="tool-grid">
              {tools.map(t => (
                <button key={t.id} type="button" className="tool-card" onClick={() => onOpen(t.id)}>
                  <span className="featured">{ic(t.icon)}</span>
                  <span className="tool-text">
                    <b>{t.title}</b>
                    <span>{t.blurb}</span>
                  </span>
                </button>
              ))}
            </div>
          </section>
        )
      })}
      {!shown.length && <p className="empty">No tool matches “{query}”.</p>}
    </>
  )
}

function initialValues(fields: Field[] = []): Record<string, string | boolean> {
  const v: Record<string, string | boolean> = {}
  for (const f of fields) {
    if (f.kind === 'check') v[f.name] = f.value ?? false
    else if (f.kind === 'number') v[f.name] = String(f.value)
    else if (f.kind === 'select') v[f.name] = f.value
    else v[f.name] = ''
  }
  return v
}

function ToolView({ tool, onBack }: { tool: Tool; onBack: () => void }) {
  const [files, setFiles] = useState<File[]>([])
  const [values, setValues] = useState(() => initialValues(tool.fields))
  const [busy, setBusy] = useState(false)
  const [result, setResult] = useState<Result | null>(null)
  const [drag, setDrag] = useState(false)
  const [formFields, setFormFields] = useState<FormField[] | null>(null)
  const [formValues, setFormValues] = useState<Record<string, string>>({})
  const input = useRef<HTMLInputElement>(null)

  useEffect(() => () => { if (result?.kind === 'file') URL.revokeObjectURL(result.url) }, [result])

  const add = (list: FileList | null) => {
    const picked = Array.from(list ?? [])
    if (!picked.length) return
    setResult(null)
    setFiles(cur => (tool.many ? [...cur, ...picked] : picked.slice(0, 1)))
  }

  // Form filling: once a PDF is chosen, find its boxes.
  useEffect(() => {
    if (!tool.form || !files[0]) { setFormFields(null); return }
    const body = new FormData()
    body.append('file', files[0])
    call('forms', body).then(r => r.json()).then((list: FormField[]) => {
      const editable = list.filter(f => !f.readOnly && !['button', 'signature', 'unknown'].includes(f.type))
      setFormFields(editable)
      setFormValues(Object.fromEntries(editable.map(f => [f.name, f.value ?? ''])))
    }).catch(err => { setFormFields(null); setResult(explain(err.message, tool)) })
  }, [tool, files])

  const missing = useMemo(() => {
    if (!files.length) return tool.many ? 'Add your files first.' : 'Add a file first.'
    if (tool.many && files.length < 2 && tool.id === 'merge') return 'Add at least two PDFs to merge.'
    for (const f of tool.fields ?? []) if ('required' in f && f.required && !String(values[f.name] ?? '').trim()) return `Fill in “${f.label}”.`
    if (tool.form && formFields && !formFields.length) return 'This PDF has no boxes to fill in.'
    return null
  }, [files, values, tool, formFields])

  async function run() {
    if (missing || busy) return
    setBusy(true)
    setResult(null)
    try {
      const body = new FormData()
      if (tool.many) files.forEach(f => body.append('files', f))
      else body.append('file', files[0])
      for (const f of tool.fields ?? []) {
        const v = values[f.name]
        if (f.kind === 'lines') String(v).split(/\r?\n/).map(s => s.trim()).filter(Boolean).forEach(line => body.append(f.name, line))
        else if (f.kind === 'check') body.append(f.name, v ? 'true' : 'false')
        else if (f.kind === 'number') { if (Number(v) > 0) body.append(f.name, String(v)) }
        else if (String(v).trim()) body.append(f.name, String(v).trim())
      }
      if (tool.form) body.append('values', JSON.stringify(formValues))
      const res = await call(tool.route, body)
      const blob = await res.blob()
      const base = files[0].name.replace(/\.[^.]+$/, '')
      const name = fileName(res, `${base}-${tool.id}`)
      const ocrPages = res.headers.get('x-ocr-page-count')
      const redacted = res.headers.get('x-redacted-word-count')
      const note = ocrPages ? `Read ${ocrPages} scanned page${ocrPages === '1' ? '' : 's'}.`
        : redacted ? `Removed ${redacted} match${redacted === '1' ? '' : 'es'}.`
        : tool.id === 'compress' ? `${formatSize(files[0].size)} → ${formatSize(blob.size)}` : undefined
      setResult({ kind: 'file', url: URL.createObjectURL(blob), name, size: blob.size, note })
    } catch (err) {
      setResult(explain(err instanceof Error ? err.message : String(err), tool))
    } finally {
      setBusy(false)
    }
  }

  const move = (i: number, by: number) => setFiles(cur => {
    const next = [...cur]
    const [f] = next.splice(i, 1)
    next.splice(Math.max(0, Math.min(next.length, i + by)), 0, f)
    return next
  })

  return (
    <div className="tool-view">
      <button className="back" type="button" onClick={onBack}>{ic('arrow-left')} All tools</button>
      <div className="tool-head">
        <span className="featured lg">{ic(tool.icon)}</span>
        <div>
          <h1>{tool.title}</h1>
          <p>{tool.blurb}</p>
        </div>
      </div>

      <div className="card">
        <div
          className={`drop${drag ? ' over' : ''}`}
          onDragOver={e => { e.preventDefault(); setDrag(true) }}
          onDragLeave={() => setDrag(false)}
          onDrop={e => { e.preventDefault(); setDrag(false); add(e.dataTransfer.files) }}
        >
          <span className="featured">{ic('upload-simple')}</span>
          <div>
            <b>{tool.many ? 'Drop your files here' : 'Drop a file here'}</b>
            <span>or</span>
          </div>
          <button className="btn neutral" type="button" onClick={() => input.current?.click()}>{ic('folder-open')} Choose {tool.many ? 'files' : 'a file'}</button>
          <input ref={input} type="file" hidden multiple={!!tool.many} accept={tool.accept} onChange={e => { add(e.target.files); e.target.value = '' }} />
        </div>

        {files.length > 0 && (
          <ul className="files">
            {files.map((f, i) => (
              <li key={`${f.name}-${i}`}>
                {ic(f.name.toLowerCase().endsWith('.pdf') ? 'file-pdf' : 'file')}
                <span className="file-name">{f.name}</span>
                <span className="file-size">{formatSize(f.size)}</span>
                {tool.many && files.length > 1 && (
                  <>
                    <button className="mini" type="button" title="Move up" disabled={i === 0} onClick={() => move(i, -1)}>{ic('caret-up')}</button>
                    <button className="mini" type="button" title="Move down" disabled={i === files.length - 1} onClick={() => move(i, 1)}>{ic('caret-down')}</button>
                  </>
                )}
                <button className="mini" type="button" title="Remove" onClick={() => setFiles(cur => cur.filter((_, j) => j !== i))}>{ic('x')}</button>
              </li>
            ))}
          </ul>
        )}

        {tool.form && formFields && formFields.length > 0 && (
          <div className="fields">
            <h3>The form’s boxes</h3>
            {formFields.map(f => (
              <label key={f.name} className={f.type === 'checkbox' ? 'check' : 'field'}>
                {f.type === 'checkbox'
                  ? <><input type="checkbox" checked={formValues[f.name] === 'true' || formValues[f.name] === 'On' || formValues[f.name] === 'Yes'} onChange={e => setFormValues(v => ({ ...v, [f.name]: e.target.checked ? 'true' : 'false' }))} /> {f.name}</>
                  : <><span>{f.name}</span><input value={formValues[f.name] ?? ''} onChange={e => setFormValues(v => ({ ...v, [f.name]: e.target.value }))} /></>}
              </label>
            ))}
          </div>
        )}

        {tool.fields && tool.fields.length > 0 && (
          <div className="fields">
            {tool.fields.map(f => <FieldInput key={f.name} field={f} value={values[f.name]} onChange={v => setValues(cur => ({ ...cur, [f.name]: v }))} />)}
          </div>
        )}

        <div className="run">
          <button className="btn primary lg" type="button" disabled={!!missing || busy} onClick={run}>
            {busy ? ic('circle-notch', 'spin') : ic(tool.icon)} {busy ? 'Working…' : tool.action}
          </button>
          {missing && !busy && <span className="hint">{missing}</span>}
          {busy && tool.needs === 'ocr' && <span className="hint">Reading scans takes a while — about a few seconds a page.</span>}
        </div>
      </div>

      {result?.kind === 'file' && (
        <div className="result ok">
          {ic('check-circle')}
          <div className="result-text">
            <b>Done — {result.name}</b>
            <span>{formatSize(result.size)}{result.note ? ` · ${result.note}` : ''}</span>
          </div>
          <a className="btn primary" href={result.url} download={result.name}>{ic('download-simple')} Download</a>
        </div>
      )}
      {result?.kind === 'error' && (
        <div className="result bad" role="alert">
          {ic('warning-circle')}
          <div className="result-text">
            <b>That didn’t work.</b>
            <span>{result.text}</span>
            {result.fix && <a href={result.fix.url} target="_blank" rel="noreferrer">{ic('download-simple')} {result.fix.label}</a>}
          </div>
        </div>
      )}
    </div>
  )
}

function FieldInput({ field, value, onChange }: { field: Field; value: string | boolean; onChange: (v: string | boolean) => void }) {
  const help = 'help' in field && field.help ? <small>{field.help}</small> : null
  if (field.kind === 'check') {
    return <label className="check"><input type="checkbox" checked={!!value} onChange={e => onChange(e.target.checked)} /> {field.label}{help}</label>
  }
  if (field.kind === 'select') {
    return (
      <label className="field"><span>{field.label}</span>
        <span className="select">
          <select value={String(value)} onChange={e => onChange(e.target.value)}>
            {field.options.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
          </select>
          {ic('caret-down')}
        </span>
        {help}
      </label>
    )
  }
  if (field.kind === 'lines') {
    return <label className="field"><span>{field.label}</span><textarea rows={4} placeholder={field.placeholder} value={String(value)} onChange={e => onChange(e.target.value)} />{help}</label>
  }
  return (
    <label className="field"><span>{field.label}</span>
      <input
        type={field.kind === 'number' ? 'number' : field.password ? 'password' : 'text'}
        min={field.kind === 'number' ? field.min : undefined} max={field.kind === 'number' ? field.max : undefined}
        placeholder={field.kind === 'text' ? field.placeholder : undefined}
        value={String(value)} onChange={e => onChange(e.target.value)} autoComplete="off"
      />
      {help}
    </label>
  )
}
