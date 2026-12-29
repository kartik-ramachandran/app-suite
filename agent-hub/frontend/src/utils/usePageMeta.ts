import { useEffect } from 'react'
import { siteUrl } from '../config/site'

/**
 * Sets the document title and description/og/twitter meta. `canonicalPath` is
 * an in-app path ('/pricing'); it is made absolute against SITE_URL.
 */
export function usePageMeta(title: string, description: string, canonicalPath?: string, robots = 'index, follow, max-image-preview:large, max-snippet:-1, max-video-preview:-1') {
  const canonical = canonicalPath ? siteUrl(canonicalPath) : undefined
  useEffect(() => {
    // Title
    document.title = title

    // Meta description
    const setMeta = (selector: string, attr: string, value: string) => {
      const el = document.querySelector(selector)
      if (el) el.setAttribute(attr, value)
    }

    setMeta('meta[name="description"]', 'content', description)
    setMeta('meta[name="title"]', 'content', title)
    setMeta('meta[property="og:title"]', 'content', title)
    setMeta('meta[property="og:description"]', 'content', description)
    setMeta('meta[property="twitter:title"]', 'content', title)
    setMeta('meta[property="twitter:description"]', 'content', description)
    setMeta('meta[name="robots"]', 'content', robots)
    setMeta('meta[name="googlebot"]', 'content', robots)

    // Canonical
    // (index.html carries no host-specific URLs, so these are created on demand.)
    if (canonical) {
      let link = document.querySelector('link[rel="canonical"]')
      if (!link) {
        link = document.createElement('link')
        link.setAttribute('rel', 'canonical')
        document.head.appendChild(link)
      }
      link.setAttribute('href', canonical)
      let ogUrl = document.querySelector('meta[property="og:url"]')
      if (!ogUrl) {
        ogUrl = document.createElement('meta')
        ogUrl.setAttribute('property', 'og:url')
        document.head.appendChild(ogUrl)
      }
      ogUrl.setAttribute('content', canonical)
    }
  }, [title, description, canonical, robots])
}
