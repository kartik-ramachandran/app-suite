import { useEffect, useLayoutEffect, useState } from 'react'
import { useParams } from 'react-router-dom'
import PhosphorIcon from '../components/PhosphorIcon'
import { useLayoutControls } from '../components/layoutContext'
import api from '../services/api'
import { errorMessage } from '../utils/errors'
import { APP } from '../app'
import ApplicationsPanel from '../features/ApplicationsPanel'
import { AdsPanel, CvsPanel } from '../features/DocsPanels'
import TailorPanel from '../features/TailorPanel'
import PracticePanel from '../features/PracticePanel'
import type { Application, Capabilities, Cv, JobAd, TailoringSummary } from '../features/types'
import '../features/jobHunt.css'

const NO_CAPS: Capabilities = { ai: false, voice: false, pdf: false, aiMessage: 'AI isn’t set up.', voiceMessage: 'Voice isn’t set up.' }

/** Every section reads the same lists, so they are loaded once and kept here as you move between them. */
export default function JobHuntPage() {
  const { section = 'applications' } = useParams()
  const { setBreadcrumbs } = useLayoutControls()
  const current = APP.nav.find(n => n.to === `/${section}`) ?? APP.nav[0]
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: APP.title, path: '/applications' }, { label: current.label }])
    document.title = `${current.label} · ${APP.title}`
  }, [setBreadcrumbs, current])

  const [cvs, setCvs] = useState<Cv[]>([])
  const [ads, setAds] = useState<JobAd[]>([])
  const [apps, setApps] = useState<Application[]>([])
  const [tailorings, setTailorings] = useState<TailoringSummary[]>([])
  const [caps, setCaps] = useState<Capabilities>(NO_CAPS)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')

  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    let live = true
    Promise.all([
      api.get<Cv[]>('/job-hunt/cvs'), api.get<JobAd[]>('/job-hunt/ads'),
      api.get<Application[]>('/job-hunt/applications'), api.get<TailoringSummary[]>('/job-hunt/tailorings'),
      api.get<Capabilities>('/job-hunt/status'),
    ]).then(([c, a, p, t, st]) => {
      if (!live) return
      setCvs(c.data); setAds(a.data); setApps(p.data); setTailorings(t.data); setCaps(st.data); setError('')
    }).catch(e => {
      if (live) setError(errorMessage(e, 'Could not load your job hunt.'))
    }).finally(() => {
      if (live) setLoading(false)
    })
    return () => { live = false }
  }, [attempt])

  return (
    <div className="jh-page">
      <div className="jh-hero">
        <h1><PhosphorIcon className={`bi ${current.icon}`} /> {current.label}</h1>
        <p>{APP.tagline}</p>
      </div>

      {error && (
        <div className="jh-error" role="alert">
          <PhosphorIcon className="bi bi-exclamation-triangle" /> {error}
          <button type="button" className="jh-btn" style={{ marginLeft: 'auto' }} onClick={() => { setLoading(true); setError(''); setAttempt(n => n + 1) }}>Try again</button>
        </div>
      )}

      {loading ? <div className="jh-card jh-empty" aria-busy="true" role="status">Loading…</div> : !error && (
        <>
          {section === 'applications' && <ApplicationsPanel apps={apps} cvs={cvs} ads={ads} tailorings={tailorings} onChange={setApps} />}
          {section === 'cvs' && <CvsPanel cvs={cvs} onChange={setCvs} />}
          {section === 'ads' && <AdsPanel ads={ads} onChange={setAds} />}
          {section === 'tailor' && <TailorPanel cvs={cvs} ads={ads} tailorings={tailorings} onTailorings={setTailorings} caps={caps} />}
          {section === 'practice' && <PracticePanel apps={apps} cvs={cvs} caps={caps} />}
        </>
      )}
    </div>
  )
}
