/**
 * Screen / camera recording engine for Signal's recorder.
 *
 * Built on the evidence-capture code from the QA release tool (getDisplayMedia
 * + microphone mixed through an AudioContext into one MediaRecorder), extended
 * with: a camera bubble drawn into the video (so it's in every recording,
 * whatever window you share), camera-only recording, a 3-2-1 countdown,
 * pause / resume, choice of microphone and camera, and screenshots.
 *
 * Frames are drawn on a worker-driven tick rather than requestAnimationFrame,
 * which stops when the window is in the background — exactly when you're
 * recording another app.
 */

export type RecordMode = 'screen-camera' | 'screen' | 'camera'
export type Corner = 'bottom-left' | 'bottom-right' | 'top-left' | 'top-right'
export type BubbleSize = 'small' | 'medium' | 'large'
export type Phase = 'idle' | 'starting' | 'countdown' | 'recording' | 'paused' | 'stopping'

export interface RecorderOptions {
  mode: RecordMode
  mic: boolean
  micId?: string
  camId?: string
  systemAudio: boolean
  corner: Corner
  bubble: BubbleSize
  countdown: boolean
}

export interface RecorderState {
  phase: Phase
  count: number          // countdown number while phase === 'countdown'
  elapsed: number        // seconds recorded, pauses excluded
  micMuted: boolean
  level: number          // 0..1 microphone level, for the meter
  error: string
  preview: MediaStream | null
}

export interface RecordingResult {
  blob: Blob
  duration: number
  width: number
  height: number
  mode: RecordMode
}

export const supportsScreen = () =>
  typeof navigator !== 'undefined' && !!navigator.mediaDevices && typeof navigator.mediaDevices.getDisplayMedia === 'function'
export const supportsCamera = () =>
  typeof navigator !== 'undefined' && !!navigator.mediaDevices && typeof navigator.mediaDevices.getUserMedia === 'function'

export function pickMimeType(): string {
  for (const c of ['video/webm;codecs=vp9,opus', 'video/webm;codecs=vp8,opus', 'video/webm']) {
    if (typeof MediaRecorder !== 'undefined' && MediaRecorder.isTypeSupported(c)) return c
  }
  return 'video/webm'
}

/** Plain-language reasons for the errors browsers throw. */
export function explainMediaError(err: unknown, what: 'screen' | 'camera' | 'mic'): string {
  const e = err as { name?: string; message?: string }
  const name = e?.name || ''
  if (name === 'NotAllowedError' || /denied|permission|cancel/i.test(e?.message || ''))
    return what === 'screen' ? 'Screen sharing was cancelled.' : `The ${what === 'camera' ? 'camera' : 'microphone'} wasn't allowed. Allow it, then try again.`
  if (name === 'NotFoundError' || name === 'OverconstrainedError')
    return what === 'camera' ? 'No camera was found. Plug one in, or record the screen only.' : 'No microphone was found. Plug one in, or turn the microphone off.'
  if (name === 'NotReadableError')
    return `The ${what === 'camera' ? 'camera' : what === 'mic' ? 'microphone' : 'screen'} is busy in another app (a video call?). Close it there and try again.`
  return e?.message || 'Recording could not start.'
}

/** A timer that keeps ticking while the window is in the background. */
function workerTicker(fps: number, onTick: () => void): () => void {
  const src = `let t=setInterval(()=>postMessage(0),${Math.round(1000 / fps)});onmessage=()=>{clearInterval(t);close()}`
  const url = URL.createObjectURL(new Blob([src], { type: 'text/javascript' }))
  const worker = new Worker(url)
  worker.onmessage = onTick
  return () => { worker.postMessage('stop'); worker.terminate(); URL.revokeObjectURL(url) }
}

function videoOf(stream: MediaStream): Promise<HTMLVideoElement> {
  const v = document.createElement('video')
  v.muted = true
  v.playsInline = true
  v.srcObject = stream
  return v.play().then(() => v)
}

const BUBBLE_FRACTION: Record<BubbleSize, number> = { small: 0.15, medium: 0.21, large: 0.3 }

export class RecorderEngine {
  state: RecorderState = { phase: 'idle', count: 0, elapsed: 0, micMuted: false, level: 0, error: '', preview: null }
  options: RecorderOptions
  private listeners = new Set<(s: RecorderState) => void>()
  private streams: MediaStream[] = []
  private audioCtx: AudioContext | null = null
  private micGain: GainNode | null = null
  private recorder: MediaRecorder | null = null
  private chunks: Blob[] = []
  private stopTicker: (() => void) | null = null
  private clockTimer: ReturnType<typeof setInterval> | null = null
  private levelTimer: ReturnType<typeof setInterval> | null = null
  private countdownTimer: ReturnType<typeof setInterval> | null = null
  private recordedMs = 0
  private resumedAt = 0
  private size = { width: 0, height: 0 }
  private finish: ((r: RecordingResult | null) => void) | null = null
  private cancelled = false

  constructor(options: RecorderOptions) { this.options = options }

  subscribe(fn: (s: RecorderState) => void) { this.listeners.add(fn); fn(this.state); return () => { this.listeners.delete(fn) } }
  private set(patch: Partial<RecorderState>) { this.state = { ...this.state, ...patch }; this.listeners.forEach(f => f(this.state)) }
  setOptions(patch: Partial<RecorderOptions>) { this.options = { ...this.options, ...patch } }

  /**
   * Ask for the screen / camera / microphone, then count down and record.
   * Must be called straight from a click (browsers require it for screen
   * sharing). Resolves with the recording when it's stopped, or null if it
   * was cancelled or couldn't start.
   */
  start(): Promise<RecordingResult | null> {
    if (this.state.phase !== 'idle') return Promise.resolve(null)
    this.cancelled = false
    this.set({ phase: 'starting', error: '', elapsed: 0, micMuted: false })
    return new Promise(resolve => {
      this.finish = resolve
      this.acquire().then(ok => { if (!ok) this.end(null) })
    })
  }

  private async acquire(): Promise<boolean> {
    const o = this.options
    const wantScreen = o.mode !== 'camera'
    const wantCamera = o.mode !== 'screen'
    let screen: MediaStream | null = null
    let camera: MediaStream | null = null
    let mic: MediaStream | null = null
    try {
      if (wantScreen) {
        if (!supportsScreen()) throw Object.assign(new Error('This window cannot record the screen.'), { name: 'Unsupported' })
        screen = await navigator.mediaDevices.getDisplayMedia({ video: { frameRate: 30 }, audio: o.systemAudio })
        this.streams.push(screen)
      }
    } catch (err) { this.set({ error: explainMediaError(err, 'screen') }); return false }
    try {
      if (wantCamera) {
        camera = await navigator.mediaDevices.getUserMedia({
          video: { deviceId: o.camId ? { exact: o.camId } : undefined, width: { ideal: 1280 }, height: { ideal: 720 }, frameRate: { ideal: 30 } },
        })
        this.streams.push(camera)
      }
    } catch (err) {
      if (o.mode === 'camera') { this.set({ error: explainMediaError(err, 'camera') }); return false }
      // Screen + camera without a camera: carry on with the screen, and say so.
      this.set({ error: explainMediaError(err, 'camera') + ' Recording the screen without it.' })
    }
    try {
      if (o.mic) {
        mic = await navigator.mediaDevices.getUserMedia({
          audio: { deviceId: o.micId ? { exact: o.micId } : undefined, echoCancellation: true, noiseSuppression: true, autoGainControl: true },
        })
        this.streams.push(mic)
      }
    } catch (err) {
      this.set({ error: explainMediaError(err, 'mic') + ' Recording without your voice.' })
    }
    if (this.cancelled) return false

    // ── Sound: microphone + the computer's sound, mixed into one track ──
    const audioTracks: MediaStreamTrack[] = []
    const systemAudio = screen?.getAudioTracks() ?? []
    if (mic || systemAudio.length) {
      this.audioCtx = new AudioContext()
      const dest = this.audioCtx.createMediaStreamDestination()
      if (mic) {
        const src = this.audioCtx.createMediaStreamSource(mic)
        this.micGain = this.audioCtx.createGain()
        const analyser = this.audioCtx.createAnalyser()
        analyser.fftSize = 512
        src.connect(this.micGain).connect(dest)
        src.connect(analyser)
        const buf = new Uint8Array(analyser.fftSize)
        this.levelTimer = setInterval(() => {
          analyser.getByteTimeDomainData(buf)
          let peak = 0
          for (const v of buf) peak = Math.max(peak, Math.abs(v - 128))
          this.set({ level: Math.min(1, peak / 64) })
        }, 100)
      }
      if (systemAudio.length) this.audioCtx.createMediaStreamSource(new MediaStream(systemAudio)).connect(dest)
      audioTracks.push(...dest.stream.getAudioTracks())
    }

    // ── Picture ──
    let videoTrack: MediaStreamTrack
    if (screen && camera) {
      videoTrack = await this.composite(screen, camera)
    } else {
      videoTrack = (screen ?? camera)!.getVideoTracks()[0]
      const s = videoTrack.getSettings()
      this.size = { width: s.width || 1280, height: s.height || 720 }
    }
    // Stopping the share from the system ends the recording.
    screen?.getVideoTracks()[0]?.addEventListener('ended', () => { if (this.state.phase !== 'idle') this.stop() })

    const combined = new MediaStream([videoTrack, ...audioTracks])
    this.set({ preview: combined })
    this.chunks = []
    const pixels = this.size.width * this.size.height
    this.recorder = new MediaRecorder(combined, {
      mimeType: pickMimeType(),
      videoBitsPerSecond: pixels > 1920 * 1080 ? 8_000_000 : pixels > 1280 * 720 ? 5_000_000 : 3_000_000,
      audioBitsPerSecond: 128_000,
    })
    this.recorder.ondataavailable = e => { if (e.data && e.data.size > 0) this.chunks.push(e.data) }
    this.recorder.onstop = () => {
      const blob = new Blob(this.chunks, { type: this.recorder?.mimeType || 'video/webm' })
      const duration = this.recordedSeconds()
      const result = this.cancelled || blob.size === 0 ? null : { blob, duration, ...this.size, mode: this.options.mode }
      this.end(result)
    }

    if (this.options.countdown) await this.countdown()
    if (this.cancelled) { this.end(null); return true }
    this.recorder.start(1000)
    this.recordedMs = 0
    this.resumedAt = performance.now()
    this.set({ phase: 'recording', elapsed: 0 })
    this.clockTimer = setInterval(() => this.set({ elapsed: this.recordedSeconds() }), 250)
    return true
  }

  private countdown(): Promise<void> {
    return new Promise(resolve => {
      let n = 3
      this.set({ phase: 'countdown', count: n })
      this.countdownTimer = setInterval(() => {
        n -= 1
        if (n <= 0 || this.cancelled) {
          if (this.countdownTimer) clearInterval(this.countdownTimer)
          this.countdownTimer = null
          resolve()
        } else this.set({ count: n })
      }, 1000)
    })
  }

  /** Draw the screen with the camera as a round bubble in a corner. */
  private async composite(screen: MediaStream, camera: MediaStream): Promise<MediaStreamTrack> {
    const [sv, cv] = await Promise.all([videoOf(screen), videoOf(camera)])
    const s = screen.getVideoTracks()[0].getSettings()
    let w = s.width || sv.videoWidth || 1920
    let h = s.height || sv.videoHeight || 1080
    if (w > 1920) { h = Math.round(h * 1920 / w); w = 1920 }
    w -= w % 2; h -= h % 2
    this.size = { width: w, height: h }
    const canvas = document.createElement('canvas')
    canvas.width = w; canvas.height = h
    const ctx = canvas.getContext('2d', { alpha: false })!
    const draw = () => {
      // Follow the shared window if it's resized.
      if (sv.videoWidth && sv.videoHeight) {
        const scale = Math.min(w / sv.videoWidth, h / sv.videoHeight)
        const dw = sv.videoWidth * scale, dh = sv.videoHeight * scale
        ctx.fillStyle = '#111'
        if (dw < w || dh < h) ctx.fillRect(0, 0, w, h)
        ctx.drawImage(sv, (w - dw) / 2, (h - dh) / 2, dw, dh)
      }
      if (cv.videoWidth) {
        const d = Math.round(Math.min(w, h) * BUBBLE_FRACTION[this.options.bubble])
        const m = Math.round(Math.min(w, h) * 0.035)
        const c = this.options.corner
        const x = c.endsWith('left') ? m : w - m - d
        const y = c.startsWith('top') ? m : h - m - d
        const side = Math.min(cv.videoWidth, cv.videoHeight)
        ctx.save()
        ctx.beginPath()
        ctx.arc(x + d / 2, y + d / 2, d / 2, 0, Math.PI * 2)
        ctx.closePath()
        ctx.shadowColor = 'rgba(0,0,0,.35)'; ctx.shadowBlur = d * 0.08
        ctx.fillStyle = '#000'; ctx.fill()
        ctx.shadowBlur = 0
        ctx.clip()
        // Mirror the camera, the way people expect to see themselves.
        ctx.translate(x + d, y); ctx.scale(-1, 1)
        ctx.drawImage(cv, (cv.videoWidth - side) / 2, (cv.videoHeight - side) / 2, side, side, 0, 0, d, d)
        ctx.restore()
        ctx.beginPath()
        ctx.arc(x + d / 2, y + d / 2, d / 2 - 2, 0, Math.PI * 2)
        ctx.lineWidth = Math.max(3, d * 0.025); ctx.strokeStyle = 'rgba(255,255,255,.92)'; ctx.stroke()
      }
    }
    draw()
    this.stopTicker = workerTicker(30, draw)
    const track = canvas.captureStream(30).getVideoTracks()[0]
    return track
  }

  private recordedSeconds() {
    const running = this.state.phase === 'recording' ? performance.now() - this.resumedAt : 0
    return (this.recordedMs + running) / 1000
  }

  pause() {
    if (this.state.phase !== 'recording' || !this.recorder) return
    this.recordedMs += performance.now() - this.resumedAt
    this.recorder.pause()
    this.set({ phase: 'paused', elapsed: this.recordedSeconds() })
  }

  resume() {
    if (this.state.phase !== 'paused' || !this.recorder) return
    this.resumedAt = performance.now()
    this.recorder.resume()
    this.set({ phase: 'recording' })
  }

  toggleMic() {
    if (!this.micGain) return
    const muted = !this.state.micMuted
    this.micGain.gain.value = muted ? 0 : 1
    this.set({ micMuted: muted })
  }

  /** Stop and keep the recording. */
  stop() {
    if (this.state.phase === 'countdown' || this.state.phase === 'starting') { this.cancel(); return }
    if (!this.recorder || this.recorder.state === 'inactive') return
    if (this.state.phase === 'recording') this.recordedMs += performance.now() - this.resumedAt
    this.set({ phase: 'stopping' })
    this.recorder.stop()
  }

  /** Stop and throw the recording away. */
  cancel() {
    this.cancelled = true
    if (this.recorder && this.recorder.state !== 'inactive') this.recorder.stop()
    else this.end(null)
  }

  private end(result: RecordingResult | null) {
    for (const t of [this.clockTimer, this.levelTimer, this.countdownTimer]) if (t) clearInterval(t)
    this.clockTimer = this.levelTimer = this.countdownTimer = null
    this.stopTicker?.(); this.stopTicker = null
    this.streams.forEach(s => s.getTracks().forEach(t => t.stop()))
    this.streams = []
    this.audioCtx?.close().catch(() => {}); this.audioCtx = null; this.micGain = null
    this.recorder = null
    this.set({ phase: 'idle', preview: null, level: 0, count: 0 })
    const done = this.finish
    this.finish = null
    done?.(result)
  }
}

/** One frame of a screen or window the person picks, as a PNG. */
export async function captureScreenshot(): Promise<{ blob: Blob; width: number; height: number }> {
  if (!supportsScreen()) throw new Error('This window cannot capture the screen.')
  let stream: MediaStream
  try {
    stream = await navigator.mediaDevices.getDisplayMedia({ video: { frameRate: 5 }, audio: false })
  } catch (err) { throw new Error(explainMediaError(err, 'screen')) }
  try {
    const video = await videoOf(stream)
    // Give the first frame time to arrive (a fresh share often starts black).
    await new Promise(r => setTimeout(r, 400))
    const s = stream.getVideoTracks()[0].getSettings()
    const canvas = document.createElement('canvas')
    canvas.width = video.videoWidth || s.width || 1280
    canvas.height = video.videoHeight || s.height || 720
    canvas.getContext('2d')!.drawImage(video, 0, 0, canvas.width, canvas.height)
    const blob = await new Promise<Blob | null>(r => canvas.toBlob(r, 'image/png'))
    if (!blob) throw new Error('The screenshot could not be made.')
    return { blob, width: canvas.width, height: canvas.height }
  } finally {
    stream.getTracks().forEach(t => t.stop())
  }
}

export async function listDevices(): Promise<{ mics: MediaDeviceInfo[]; cams: MediaDeviceInfo[] }> {
  if (!navigator.mediaDevices?.enumerateDevices) return { mics: [], cams: [] }
  const all = await navigator.mediaDevices.enumerateDevices()
  return { mics: all.filter(d => d.kind === 'audioinput'), cams: all.filter(d => d.kind === 'videoinput') }
}
