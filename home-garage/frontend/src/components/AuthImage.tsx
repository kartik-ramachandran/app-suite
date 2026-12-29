import { useEffect, useRef, useState } from 'react'
import api from '../services/api'

// Photos are only served to their signed-in owner, so an <img src> (which can't
// send the session) can't load them directly: they are fetched with the session
// and shown from an in-memory blob URL, cached for the life of the page. The URL
// carries a version (?v=…), so a replaced photo is fetched again.
const cache = new Map<string, Promise<string>>()

function load(url: string): Promise<string> {
  let p = cache.get(url)
  if (!p) {
    p = api.get<Blob>(url, { responseType: 'blob' }).then(r => URL.createObjectURL(r.data))
    p.catch(() => cache.delete(url))
    cache.set(url, p)
  }
  return p
}

interface Props {
  /** The API path of the photo (from the record's imageUrl), relative to /api. */
  src: string
  alt: string
  className?: string
  /** Wrap in a link that opens the full photo in a new tab. */
  link?: boolean
}

/** A stored photo, loaded when it scrolls into view. */
export default function AuthImage({ src, alt, className, link }: Props) {
  const [loaded, setLoaded] = useState<{ src: string; url: string } | null>(null)
  const [failed, setFailed] = useState<string | null>(null)
  const ref = useRef<HTMLSpanElement>(null)

  useEffect(() => {
    let live = true
    const start = () => load(src).then(url => { if (live) setLoaded({ src, url }) }, () => { if (live) setFailed(src) })
    const el = ref.current
    if (!el || typeof IntersectionObserver === 'undefined') { void start(); return () => { live = false } }
    const io = new IntersectionObserver(entries => {
      if (entries.some(e => e.isIntersecting)) { io.disconnect(); void start() }
    }, { rootMargin: '200px' })
    io.observe(el)
    return () => { live = false; io.disconnect() }
  }, [src])

  const url = loaded?.src === src ? loaded.url : null
  if (!url) {
    return <span ref={ref} className={`${className ?? ''} hx-img-placeholder`} role="img" aria-label={failed === src ? `${alt} (couldn't load)` : alt} />
  }
  const img = <img className={className} src={url} alt={alt} />
  return link ? <a href={url} target="_blank" rel="noreferrer" aria-label={`Open ${alt} full size`}>{img}</a> : img
}
