import PhosphorIcon from './PhosphorIcon'
import { useState, useRef, useEffect } from 'react'
import api from '../services/api'
import { errorMessage } from '../utils/errors'
import type { AvatarSynthesizer, SpeechRecognizer, SpeechResult, SpeechSdk } from '../types/speechSdk'
import './AvatarPanel.css'

interface AvatarPanelProps {
  mode?: 'calendar' | 'general'
  systemPrompt?: string
  greeting?: string
  onTranscript?: (messages: TranscriptMsg[]) => void
  compact?: boolean
}

interface TranscriptMsg { role: 'user' | 'agent'; text: string }

const LISA_STYLES = ['casual-sitting', 'graceful-sitting', 'graceful-standing', 'technical-sitting', 'technical-standing']

export default function AvatarPanel({ mode = 'calendar', systemPrompt, greeting, onTranscript, compact = false }: AvatarPanelProps) {
  const [state, setState] = useState<'idle' | 'connecting' | 'active'>('idle')
  const [selectedStyle, setSelectedStyle] = useState('casual-sitting')
  const [transcript, setTranscript] = useState<TranscriptMsg[]>([])
  const [isAgentSpeaking, setIsAgentSpeaking] = useState(false)
  const [isListening, setIsListening] = useState(false)
  const [error, setError] = useState('')
  const [dailyBriefing, setDailyBriefing] = useState<string | null>(null)

  const videoRef = useRef<HTMLVideoElement>(null)
  const transcriptRef = useRef<HTMLDivElement>(null)
  const synthRef = useRef<AvatarSynthesizer | null>(null)
  const recognizerRef = useRef<SpeechRecognizer | null>(null)
  const sdkRef = useRef<SpeechSdk | null>(null)
  // Latest callback without re-running the transcript effect when the parent re-renders.
  const onTranscriptRef = useRef(onTranscript)
  useEffect(() => { onTranscriptRef.current = onTranscript })
  const sessionIdRef = useRef('')

  useEffect(() => {
    loadDailyBriefing()
  }, [])

  useEffect(() => {
    if (transcriptRef.current)
      transcriptRef.current.scrollTop = transcriptRef.current.scrollHeight
    onTranscriptRef.current?.(transcript)
  }, [transcript])

  const loadDailyBriefing = async () => {
    try {
      const tz = Intl.DateTimeFormat().resolvedOptions().timeZone
      const res = await api.get(`/avatar/daily-briefing?timezone=${encodeURIComponent(tz)}`)
      setDailyBriefing(res.data.spoken)
    } catch { /* non-fatal */ }
  }

  const loadSdk = async (): Promise<SpeechSdk> => {
    if (window.SpeechSDK) return window.SpeechSDK
    return new Promise<SpeechSdk>((resolve, reject) => {
      const script = document.createElement('script')
      script.src = 'https://aka.ms/csspeech/jsbrowserpackageraw'
      script.onload = () => (window.SpeechSDK ? resolve(window.SpeechSDK) : reject(new Error('Failed to load Azure Speech SDK')))
      script.onerror = () => reject(new Error('Failed to load Azure Speech SDK'))
      document.head.appendChild(script)
    })
  }

  const addMessage = (role: 'user' | 'agent', text: string) => {
    setTranscript(prev => [...prev, { role, text }])
  }

  const speakText = async (text: string) => {
    const synth = synthRef.current, sdk = sdkRef.current
    if (!synth || !sdk) return
    setIsAgentSpeaking(true)
    try {
      await new Promise<void>((resolve, reject) => {
        synth.speakTextAsync(
          text,
          (result: SpeechResult) => {
            if (result?.reason === sdk.ResultReason.SynthesizingAudioCompleted) resolve()
            else reject(new Error(result?.errorDetails ?? 'Avatar synthesis failed'))
          },
          (err: unknown) => reject(new Error(typeof err === 'string' ? err : JSON.stringify(err)))
        )
      })
    } catch (e) {
      setError(errorMessage(e, 'Avatar speech failed'))
    } finally {
      setIsAgentSpeaking(false)
    }
  }

  const sendToLlm = async (userText: string) => {
    setIsListening(false)
    setIsAgentSpeaking(true)
    try {
      const { data } = await api.post('/avatar/llm', {
        sessionId: sessionIdRef.current,
        userText,
        systemPrompt,
        mode,
      })
      if (data.reply) {
        addMessage('agent', data.reply)
        await speakText(data.reply)
      }
    } catch { /* silently ignore */ }
    finally {
      setIsAgentSpeaking(false)
      setIsListening(true)
    }
  }

  const startCall = async () => {
    setError('')
    setState('connecting')

    try {
      const { data } = await api.get('/avatar/token', {
        params: { avatarCharacter: 'lisa', avatarStyle: selectedStyle }
      })
      sessionIdRef.current = data.sessionId

      let iceServers: RTCIceServer[] = []
      try {
        const { data: ice } = await api.get('/avatar/ice-token')
        iceServers = [{ urls: ice.Urls, username: ice.Username, credential: ice.Password }]
      } catch (iceErr) {
        throw new Error(`Azure relay ICE token failed: ${errorMessage(iceErr, 'unknown error')}`)
      }

      const SDK = await loadSdk()
      sdkRef.current = SDK

      const speechConfig = SDK.SpeechConfig.fromAuthorizationToken(data.token, data.region)
      speechConfig.speechSynthesisVoiceName = data.ttsVoice

      const avatarConfig = new SDK.AvatarConfig(data.avatarCharacter, data.avatarStyle)
      const peerConnection = new RTCPeerConnection({ iceServers })

      peerConnection.ontrack = (ev: RTCTrackEvent) => {
        if (ev.streams.length > 0 && videoRef.current && !videoRef.current.srcObject) {
          videoRef.current.srcObject = ev.streams[0]
          videoRef.current.play().catch(() => {})
        }
      }

      peerConnection.addTransceiver('video', { direction: 'sendrecv' })
      peerConnection.addTransceiver('audio', { direction: 'sendrecv' })

      const synth = new SDK.AvatarSynthesizer(speechConfig, avatarConfig)
      synthRef.current = synth

      const startResult = await synth.startAvatarAsync(peerConnection)
      if (startResult?.reason === SDK.ResultReason.Canceled)
        throw new Error(`Avatar failed to start: ${startResult.errorDetails || 'service unavailable'}`)

      const audioConfig = SDK.AudioConfig.fromDefaultMicrophoneInput()
      const recognizer = new SDK.SpeechRecognizer(speechConfig, audioConfig)
      recognizerRef.current = recognizer
      recognizer.recognized = async (_sender, e) => {
        const text = e.result?.text?.trim()
        if (!text) return
        addMessage('user', text)
        await sendToLlm(text)
      }
      recognizer.startContinuousRecognitionAsync()
      setIsListening(true)
      setState('active')

      const greetText = greeting ?? dailyBriefing ?? "Hello! I'm your personal AI work agent. How can I help you today?"
      addMessage('agent', greetText)
      await speakText(greetText)
    } catch (err) {
      setError(errorMessage(err, 'Failed to start avatar. Check Azure Speech configuration.'))
      setState('idle')
    }
  }

  const endCall = async () => {
    setIsListening(false)
    setIsAgentSpeaking(false)
    try {
      recognizerRef.current?.stopContinuousRecognitionAsync()
      recognizerRef.current?.close()
      await synthRef.current?.stopAvatarAsync()
      synthRef.current?.close()
    } catch { /* ignore cleanup */ }
    recognizerRef.current = null
    synthRef.current = null
    if (videoRef.current) videoRef.current.srcObject = null
    if (sessionIdRef.current) {
      await api.delete(`/avatar/session/${sessionIdRef.current}`).catch(() => {})
      sessionIdRef.current = ''
    }
    setState('idle')
  }

  if (compact) return (
    <div className="avp-stack">
      <div className="avp-row">
        {state === 'idle' && (
          <div className="avp-note">
            <PhosphorIcon className="bi bi-person-video2 avp-icon" />
            <div className="avp-note-2">Avatar ready</div>
          </div>
        )}
        {state === 'connecting' && <div className="spinner avp-block" />}
        <video ref={videoRef} autoPlay playsInline style={{ width: '100%', height: '100%', objectFit: 'cover', display: state === 'active' ? 'block' : 'none' }} />
        {state === 'active' && (
          <div className="avp-row-2">
            <span style={{ width: 6, height: 6, borderRadius: '50%', background: isAgentSpeaking ? '#22c55e' : '#888', animation: isAgentSpeaking ? 'pulse 1s infinite' : 'none' }} />
            {isAgentSpeaking ? 'Speaking' : isListening ? 'Listening' : 'Idle'}
          </div>
        )}
      </div>
      {error && <div className="avp-note-3">{error}</div>}
      {state === 'idle'
        ? <button className="btn btn-primary avp-button" onClick={startCall}>
            <PhosphorIcon className="bi bi-play-fill" />Start Briefing
          </button>
        : <button className="btn btn-secondary" style={{ fontSize: 12, height: 32, color: '#ef4444' }} onClick={endCall}>
            <PhosphorIcon className="bi bi-stop-fill" />End
          </button>
      }
    </div>
  )

  return (
    <div className="avp-stack-2">
      <div className="avp-grid">

        {/* Avatar video */}
        <div className="avp-row-3">
          {state === 'idle' && (
            <div className="avp-note-4">
              <PhosphorIcon className="bi bi-person-video2 avp-icon-2" />
              <div className="avp-note-5">Lisa — Personal Work Agent</div>
              <div className="avp-note-6">Connect Azure Speech to activate avatar</div>
            </div>
          )}
          {state === 'connecting' && (
            <div className="avp-stack-3">
              <div className="spinner avp-block-2" />
              <div className="avp-note-7">Connecting avatar…</div>
            </div>
          )}
          <video ref={videoRef} autoPlay playsInline style={{ width: '100%', height: '100%', objectFit: 'cover', display: state === 'active' ? 'block' : 'none' }} />
          {state === 'active' && (
            <div className="avp-row-4">
              <span style={{ width: 8, height: 8, borderRadius: '50%', background: isAgentSpeaking ? '#22c55e' : '#888', flexShrink: 0, animation: isAgentSpeaking ? 'pulse 1s infinite' : 'none' }} />
              {isAgentSpeaking ? 'Agent speaking' : isListening ? 'Listening…' : 'Idle'}
            </div>
          )}
        </div>

        {/* Controls */}
        <div className="avp-stack-4">
          {/* Style picker */}
          {state === 'idle' && (
            <div className="card avp-card">
              <div className="avp-note-8">AVATAR STYLE</div>
              <div className="avp-stack-5">
                {LISA_STYLES.map(s => (
                  <button key={s} onClick={() => setSelectedStyle(s)} style={{
                    textAlign: 'left', padding: '5px 8px', borderRadius: 6, fontSize: 12, cursor: 'pointer',
                    background: selectedStyle === s ? 'var(--primary)' : 'transparent',
                    color: selectedStyle === s ? '#fff' : 'var(--text-secondary)',
                    border: 'none', fontWeight: selectedStyle === s ? 600 : 400,
                  }}>
                    {s.split('-').map(w => w.charAt(0).toUpperCase() + w.slice(1)).join(' ')}
                  </button>
                ))}
              </div>
            </div>
          )}

          {/* Transcript */}
          <div className="card avp-card-2">
            <div className="avp-note-8">TRANSCRIPT</div>
            <div ref={transcriptRef} className="avp-stack-6">
              {transcript.length === 0
                ? <div className="avp-note-9">Conversation will appear here…</div>
                : transcript.map((m, i) => (
                  <div key={i} className="avp-stack-7">
                    <span style={{ fontSize: 10, fontWeight: 700, textTransform: 'uppercase', letterSpacing: 0.5, color: m.role === 'user' ? 'var(--primary)' : 'var(--text-muted)' }}>{m.role === 'user' ? 'You' : 'Agent'}</span>
                    <span className="avp-note-10">{m.text}</span>
                  </div>
                ))
              }
            </div>
          </div>

          {error && <div className="avp-note-11">{error}</div>}

          {state === 'idle'
            ? <button className="btn btn-primary avp-button-2" onClick={startCall}>
                <PhosphorIcon className="bi bi-play-circle" />Start Avatar Session
              </button>
            : state === 'connecting'
              ? <button className="btn btn-secondary avp-button-2" disabled><div className="spinner avp-block-3" />Connecting…</button>
              : <button style={{ height: 40, borderRadius: 8, border: 'none', background: '#ef4444', color: '#fff', fontSize: 14, fontWeight: 600, cursor: 'pointer', display: 'flex', alignItems: 'center', justifyContent: 'center', gap: 8 }} onClick={endCall}>
                  <PhosphorIcon className="bi bi-stop-circle" />End Session
                </button>
          }
        </div>
      </div>

      {state === 'idle' && (
        <div className="avp-row-5">
          <PhosphorIcon className="bi bi-info-circle avp-icon-3" />
          Start a session to talk with a lifelike AI avatar — it listens, thinks, and answers out loud.
        </div>
      )}
    </div>
  )
}
