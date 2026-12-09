import { useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import {
  CameraIcon, HourglassIcon, InfoIcon, MicrophoneIcon, MicrophoneSlashIcon, MonitorIcon, PauseIcon, PlayIcon,
  SpeakerHighIcon, StopIcon, TrashIcon, UploadSimpleIcon, VideoCameraIcon, WebcamIcon,
} from './icons'
import { clock } from './recordingsApi'
import {
  RecorderEngine, captureScreenshot, listDevices, supportsCamera, supportsScreen,
  type Corner, type BubbleSize, type RecordMode, type RecorderOptions, type RecorderState, type RecordingResult,
} from './recorderEngine'

const PREFS_KEY = 'signal.recorder.v1'
const loadPrefs = (): RecorderOptions => {
  const base: RecorderOptions = { mode: 'screen-camera', mic: true, systemAudio: true, corner: 'bottom-left', bubble: 'medium', countdown: true }
  try { return { ...base, ...JSON.parse(localStorage.getItem(PREFS_KEY) || '{}') } } catch { return base }
}

const MODES: { key: RecordMode; Icon: typeof MonitorIcon; title: string; text: string }[] = [
  { key: 'screen-camera', Icon: WebcamIcon, title: 'Screen + camera', text: 'Your screen with you in a bubble' },
  { key: 'screen', Icon: MonitorIcon, title: 'Screen only', text: 'Just the screen and your voice' },
  { key: 'camera', Icon: VideoCameraIcon, title: 'Camera only', text: 'A video message to camera' },
]
const CORNERS: Corner[] = ['top-left', 'top-right', 'bottom-left', 'bottom-right']

interface Props {
  onRecorded: (r: RecordingResult) => void
  onScreenshot: (shot: { blob: Blob; width: number; height: number }) => void
  onUpload: (files: File[]) => void
  busy?: boolean
}

type PipWindow = Window & typeof globalThis
interface DocumentPictureInPicture { requestWindow(o?: { width?: number; height?: number }): Promise<PipWindow> }
const docPip = (): DocumentPictureInPicture | undefined => (window as unknown as { documentPictureInPicture?: DocumentPictureInPicture }).documentPictureInPicture

/** Copy this page's styles into the floating controls window. */
function adoptStyles(target: Document) {
  for (const sheet of Array.from(document.styleSheets)) {
    try {
      const style = target.createElement('style')
      style.textContent = Array.from(sheet.cssRules).map(r => r.cssText).join('\n')
      target.head.append(style)
    } catch {
      if (sheet.href) { const l = target.createElement('link'); l.rel = 'stylesheet'; l.href = sheet.href; target.head.append(l) }
    }
  }
  target.documentElement.className = document.documentElement.className
  target.body.className = 'rec-pip-body'
}

export default function Recorder({ onRecorded, onScreenshot, onUpload, busy }: Props) {
  const [opts, setOpts] = useState<RecorderOptions>(loadPrefs)
  const [state, setState] = useState<RecorderState | null>(null)
  const [devices, setDevices] = useState<{ mics: MediaDeviceInfo[]; cams: MediaDeviceInfo[] }>({ mics: [], cams: [] })
  const [shotError, setShotError] = useState('')
  const [shooting, setShooting] = useState(false)
  const [pip, setPip] = useState<PipWindow | null>(null)
  const engine = useRef<RecorderEngine | null>(null)
  const preview = useRef<HTMLVideoElement>(null)
  const fileInput = useRef<HTMLInputElement>(null)

  const update = (patch: Partial<RecorderOptions>) => {
    setOpts(o => {
      const next = { ...o, ...patch }
      localStorage.setItem(PREFS_KEY, JSON.stringify(next))
      engine.current?.setOptions(patch)
      return next
    })
  }

  useEffect(() => {
    const refresh = () => listDevices().then(setDevices).catch(() => {})
    refresh()
    navigator.mediaDevices?.addEventListener?.('devicechange', refresh)
    return () => {
      navigator.mediaDevices?.removeEventListener?.('devicechange', refresh)
      engine.current?.cancel()
    }
  }, [])

  useEffect(() => {
    if (preview.current) preview.current.srcObject = state?.preview ?? null
  }, [state?.preview])

  const phase = state?.phase ?? 'idle'
  const live = phase !== 'idle'
  const needsScreen = opts.mode !== 'camera'
  const canRecord = needsScreen ? supportsScreen() : supportsCamera()

  const start = async () => {
    setShotError('')
    const e = new RecorderEngine(opts)
    engine.current = e
    const unsubscribe = e.subscribe(setState)
    // Floating controls that stay on top of whatever you're recording. They
    // must open straight from the click, so before the screen picker.
    let win: PipWindow | null = null
    const dp = docPip()
    if (dp) {
      try {
        win = await dp.requestWindow({ width: 300, height: opts.mode === 'screen' ? 96 : 236 })
        adoptStyles(win.document)
        win.addEventListener('pagehide', () => setPip(null))
        setPip(win)
      } catch { win = null }
    }
    const result = await e.start()
    unsubscribe()
    setState(e.state)
    try { win?.close() } catch { /* already closed */ }
    setPip(null)
    // Devices get their real names once permission has been given.
    listDevices().then(setDevices).catch(() => {})
    if (result) onRecorded(result)
  }

  const screenshot = async () => {
    setShotError(''); setShooting(true)
    try { onScreenshot(await captureScreenshot()) }
    catch (err) { setShotError((err as Error).message) }
    finally { setShooting(false) }
  }

  const controls = (compact: boolean) => (
    <div className={`rec-live${compact ? ' rec-live-compact' : ''}`}>
      {phase === 'countdown' ? (
        <div className="rec-count" aria-live="assertive">{state?.count}</div>
      ) : (
        <div className="rec-clock">
          <span className={`rec-dot${phase === 'paused' ? ' paused' : ''}`} />
          <b>{clock(state?.elapsed ?? 0)}</b>
          <span className="rec-phase">{phase === 'paused' ? 'Paused' : phase === 'stopping' ? 'Saving…' : phase === 'starting' ? 'Choose what to share…' : 'Recording'}</span>
        </div>
      )}
      {opts.mic && (
        <span className="rec-meter" title="Microphone level"><span style={{ width: `${Math.round((state?.micMuted ? 0 : state?.level ?? 0) * 100)}%` }} /></span>
      )}
      <div className="rec-buttons">
        {phase === 'paused'
          ? <button className="rec-btn" onClick={() => engine.current?.resume()} title="Carry on recording"><PlayIcon weight="fill" /> Resume</button>
          : <button className="rec-btn" disabled={phase !== 'recording'} onClick={() => engine.current?.pause()} title="Pause"><PauseIcon weight="fill" /> Pause</button>}
        {opts.mic && (
          <button className={`rec-btn${state?.micMuted ? ' on' : ''}`} onClick={() => engine.current?.toggleMic()} title={state?.micMuted ? 'Unmute microphone' : 'Mute microphone'}>
            {state?.micMuted ? <MicrophoneSlashIcon weight="fill" /> : <MicrophoneIcon weight="fill" />}
          </button>
        )}
        <button className="rec-btn danger" onClick={() => engine.current?.cancel()} title="Stop and throw this recording away"><TrashIcon /></button>
        <button className="rec-btn stop" onClick={() => engine.current?.stop()} disabled={phase === 'stopping'}><StopIcon weight="fill" /> Stop</button>
      </div>
      {opts.mode === 'screen-camera' && (
        <div className="rec-corners" role="group" aria-label="Camera bubble position">
          {CORNERS.map(c => (
            <button key={c} className={`rec-corner c-${c}${opts.corner === c ? ' on' : ''}`} onClick={() => update({ corner: c })} title={`Bubble ${c.replace('-', ' ')}`} aria-label={`Bubble ${c.replace('-', ' ')}`} />
          ))}
        </div>
      )}
    </div>
  )

  return (
    <section className="rec-card">
      {!live ? (
        <>
          <div className="rec-modes" role="radiogroup" aria-label="What to record">
            {MODES.map(m => (
              <button key={m.key} role="radio" aria-checked={opts.mode === m.key} className={`rec-mode${opts.mode === m.key ? ' on' : ''}`} onClick={() => update({ mode: m.key })}>
                <m.Icon size={22} />
                <span><b>{m.title}</b><small>{m.text}</small></span>
              </button>
            ))}
          </div>

          <div className="rec-options">
            <label className="rec-check">
              <input type="checkbox" checked={opts.mic} onChange={e => update({ mic: e.target.checked })} />
              <MicrophoneIcon /> Microphone
            </label>
            {opts.mic && devices.mics.length > 1 && (
              <select className="rec-select" value={opts.micId ?? ''} onChange={e => update({ micId: e.target.value || undefined })} aria-label="Microphone">
                <option value="">Default microphone</option>
                {devices.mics.filter(d => d.deviceId && d.deviceId !== 'default').map((d, i) => <option key={d.deviceId} value={d.deviceId}>{d.label || `Microphone ${i + 1}`}</option>)}
              </select>
            )}
            {needsScreen && (
              <label className="rec-check" title="Sound playing on this computer (a video, a call) — included when you share a whole screen">
                <input type="checkbox" checked={opts.systemAudio} onChange={e => update({ systemAudio: e.target.checked })} />
                <SpeakerHighIcon /> Computer sound
              </label>
            )}
            {opts.mode !== 'screen' && devices.cams.length > 1 && (
              <select className="rec-select" value={opts.camId ?? ''} onChange={e => update({ camId: e.target.value || undefined })} aria-label="Camera">
                <option value="">Default camera</option>
                {devices.cams.filter(d => d.deviceId).map((d, i) => <option key={d.deviceId} value={d.deviceId}>{d.label || `Camera ${i + 1}`}</option>)}
              </select>
            )}
            {opts.mode === 'screen-camera' && (
              <>
                <span className="rec-field">
                  Bubble
                  <span className="rec-corners inline" role="group" aria-label="Camera bubble position">
                    {CORNERS.map(c => (
                      <button key={c} className={`rec-corner c-${c}${opts.corner === c ? ' on' : ''}`} onClick={() => update({ corner: c })} aria-label={`Bubble ${c.replace('-', ' ')}`} title={`Bubble ${c.replace('-', ' ')}`} />
                    ))}
                  </span>
                  <select className="rec-select small" value={opts.bubble} onChange={e => update({ bubble: e.target.value as BubbleSize })} aria-label="Bubble size">
                    <option value="small">Small</option>
                    <option value="medium">Medium</option>
                    <option value="large">Large</option>
                  </select>
                </span>
              </>
            )}
            <label className="rec-check">
              <input type="checkbox" checked={opts.countdown} onChange={e => update({ countdown: e.target.checked })} />
              <HourglassIcon /> 3-2-1 countdown
            </label>
          </div>

          <div className="rec-actions">
            <button className="rec-start" onClick={start} disabled={!canRecord || busy}>
              <span className="rec-start-dot" /> Start recording
            </button>
            <button className="rec-secondary" onClick={screenshot} disabled={!supportsScreen() || shooting || busy}>
              <CameraIcon /> {shooting ? 'Choose what to capture…' : 'Take a screenshot'}
            </button>
            <button className="rec-secondary" onClick={() => fileInput.current?.click()} disabled={busy}>
              <UploadSimpleIcon /> Upload a video or picture
            </button>
            <input ref={fileInput} type="file" hidden multiple accept="video/*,audio/*,image/*"
              onChange={e => { const f = Array.from(e.target.files || []); e.target.value = ''; if (f.length) onUpload(f) }} />
          </div>
          {!canRecord && <p className="rec-note">This window can't record the screen. Open Signal in Atrium or a recent Chrome or Edge.</p>}
          {(state?.error || shotError) && <p className="rec-error" role="alert">{shotError || state?.error}</p>}
          <p className="rec-hint">
            <InfoIcon />
            {opts.mode === 'camera'
              ? 'Look at the camera and talk. Pause any time; stop when you\'re done.'
              : 'You\'ll pick a screen or a window. A small control window stays on top so you can pause or stop from anywhere.'}
          </p>
        </>
      ) : (
        <div className="rec-running">
          <div className="rec-preview">
            <video ref={preview} muted playsInline autoPlay />
            {phase === 'countdown' && <div className="rec-preview-count">{state?.count}</div>}
            {phase === 'starting' && <div className="rec-preview-wait">Choose what to share in the window that opened…</div>}
          </div>
          {controls(false)}
          {state?.error && <p className="rec-error" role="status">{state.error}</p>}
        </div>
      )}
      {pip && createPortal(controls(true), pip.document.body)}
    </section>
  )
}
