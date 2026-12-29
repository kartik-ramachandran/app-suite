import { useCallback, useEffect, useRef, useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import { errorMessage } from '../utils/errors'

/** Long enough for a full interview answer, well inside whisper's 25 MB limit. */
const MAX_SECONDS = 10 * 60
const fmt = (s: number) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`

interface Props {
  /** False when no speech-to-text is set up: the button explains instead of recording. */
  available: boolean
  unavailableMessage: string
  onText: (text: string) => void
  onError: (message: string) => void
}

/**
 * Record a spoken answer, with a level meter so you can see the mic hears you,
 * then transcribe it into the answer box to read over before asking for
 * feedback. (The recorder from Atrium's Life Manager, cut down to one answer.)
 * The audio goes to this app's own service and is not kept.
 */
export default function VoiceAnswer({ available, unavailableMessage, onText, onError }: Props) {
  const [recording, setRecording] = useState(false)
  const [busy, setBusy] = useState(false)
  const [seconds, setSeconds] = useState(0)
  const [levels, setLevels] = useState<number[]>(() => Array(16).fill(0.08))
  const recorderRef = useRef<MediaRecorder | null>(null)
  const chunksRef = useRef<Blob[]>([])
  const streamRef = useRef<MediaStream | null>(null)
  const audioCtxRef = useRef<AudioContext | null>(null)
  const rafRef = useRef<number | null>(null)
  const tickRef = useRef<ReturnType<typeof setInterval> | null>(null)
  const startedRef = useRef(0)

  // A dangling stream keeps the browser's recording light on after you leave the page.
  const teardown = useCallback(() => {
    if (rafRef.current) cancelAnimationFrame(rafRef.current)
    if (tickRef.current) clearInterval(tickRef.current)
    rafRef.current = null
    tickRef.current = null
    audioCtxRef.current?.close().catch(() => {})
    audioCtxRef.current = null
    streamRef.current?.getTracks().forEach(t => t.stop())
    streamRef.current = null
  }, [])
  useEffect(() => teardown, [teardown])

  const upload = async (blob: Blob) => {
    if (blob.size < 1200) { onError('That was too short to hear. Try speaking for a few seconds.'); return }
    setBusy(true)
    try {
      const form = new FormData()
      form.append('audio', blob, 'answer.webm')
      const { data } = await api.post<{ text: string }>('/job-hunt/transcribe', form, { headers: { 'Content-Type': 'multipart/form-data' }, timeout: 180000 })
      if (data.text) onText(data.text)
      else onError('Nothing could be heard in that recording.')
    } catch (e) {
      onError(errorMessage(e, 'That recording couldn’t be transcribed. Type your answer instead.'))
    } finally { setBusy(false) }
  }

  const stop = () => {
    if (recorderRef.current && recorderRef.current.state !== 'inactive') recorderRef.current.stop()
    setRecording(false)
    setLevels(Array(16).fill(0.08))
  }

  const start = async () => {
    if (!available) { onError(unavailableMessage); return }
    if (!navigator.mediaDevices?.getUserMedia) { onError('This browser can’t record audio. Type your answer instead.'); return }
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true } })
      streamRef.current = stream
      const ctx = new AudioContext()
      audioCtxRef.current = ctx
      const analyser = ctx.createAnalyser()
      analyser.fftSize = 128
      ctx.createMediaStreamSource(stream).connect(analyser)
      const buf = new Uint8Array(analyser.frequencyBinCount)
      const draw = () => {
        analyser.getByteFrequencyData(buf)
        const avg = buf.reduce((a, b) => a + b, 0) / buf.length / 255
        setLevels(prev => [...prev.slice(1), Math.max(0.08, Math.min(1, avg * 2.4))])
        rafRef.current = requestAnimationFrame(draw)
      }
      draw()
      const mime = MediaRecorder.isTypeSupported('audio/webm;codecs=opus') ? 'audio/webm;codecs=opus'
        : MediaRecorder.isTypeSupported('audio/webm') ? 'audio/webm' : ''
      const rec = new MediaRecorder(stream, mime ? { mimeType: mime } : undefined)
      chunksRef.current = []
      rec.ondataavailable = e => { if (e.data.size > 0) chunksRef.current.push(e.data) }
      rec.onstop = () => {
        const blob = new Blob(chunksRef.current, { type: 'audio/webm' })
        teardown()
        void upload(blob)
      }
      rec.start(1000)
      recorderRef.current = rec
      startedRef.current = Date.now()
      setSeconds(0)
      setRecording(true)
      tickRef.current = setInterval(() => {
        const s = (Date.now() - startedRef.current) / 1000
        setSeconds(s)
        if (s >= MAX_SECONDS) stop()
      }, 250)
    } catch (e) {
      const name = e instanceof DOMException ? e.name : ''
      onError(name === 'NotAllowedError' ? 'Microphone access was blocked. Allow it in the browser, then try again.'
        : name === 'NotFoundError' ? 'No microphone was found.' : 'Recording couldn’t start.')
      teardown()
    }
  }

  return (
    <div className="jh-voice">
      {recording ? (
        <button type="button" className="jh-btn jh-btn-rec" onClick={stop} aria-label={`Stop recording (${fmt(seconds)})`}>
          <PhosphorIcon className="bi bi-stop-fill" /> Stop {fmt(seconds)}
        </button>
      ) : (
        <button type="button" className="jh-btn" onClick={() => void start()} disabled={busy}
          title={available ? 'Record your answer' : unavailableMessage}>
          <PhosphorIcon className="bi bi-mic" /> {busy ? 'Transcribing…' : 'Record answer'}
        </button>
      )}
      {recording && (
        <span className="jh-levels" aria-hidden="true">
          {levels.map((l, i) => <span key={i} style={{ height: `${Math.round(l * 100)}%` }} />)}
        </span>
      )}
      <span className="jh-sr" role="status">{recording ? 'Recording' : busy ? 'Transcribing' : ''}</span>
    </div>
  )
}
