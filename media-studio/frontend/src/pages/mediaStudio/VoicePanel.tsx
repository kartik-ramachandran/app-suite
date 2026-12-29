import PhosphorIcon from '../../components/PhosphorIcon'
import VoiceRecorder from '../../components/VoiceRecorder'
import type { PersonaSummary } from '../../types/persona'
import type { PromptStyle } from '../createPrompt/types'
import { DraftActions, QuickRefinements, StyleSelect } from './BenchParts'
import type { VoiceBench } from './useBenches'
import type { DraftTools } from './useDraftTools'

interface VoicePanelProps {
  bench: VoiceBench
  tools: DraftTools
  style: PromptStyle
  onStyleChange: (style: PromptStyle) => void
  personas: PersonaSummary[]
  personaId: number | null
  onPersonaChange: (id: number | null) => void
}

/** Voice tab: record an idea, then see its transcript beside the structured prompt. */
export default function VoicePanel({ bench, tools, style, onStyleChange, personas, personaId, onPersonaChange }: VoicePanelProps) {
  const { transcript, output } = bench
  return (
    <div className="ms-panel">
      <div className="ms-panel-header">
        <div className="ms-panel-icon ms-panel-icon--voice">
          <PhosphorIcon className="bi bi-mic" />
        </div>
        <div>
          <div className="ms-panel-title">Voice to Prompt</div>
          <div className="ms-panel-sub">Speak your idea and we'll turn it into a structured AI prompt</div>
        </div>
        <span className="ms-badge">Free</span>
      </div>

      <div className="ms-panel-body">
        <div className="ms-row-2 mstudio-block-2">
          <StyleSelect value={style} onChange={onStyleChange} />
          <div className="pg-form-group">
            <label className="pg-label">Persona</label>
            <select className="ms-select" value={personaId ?? ''} onChange={e => onPersonaChange(e.target.value ? parseInt(e.target.value) : null)}>
              <option value="">Default AI</option>
              {personas.map(p => <option key={p.id} value={p.id}>{p.icon} {p.name}</option>)}
            </select>
          </div>
        </div>

        <div className="ms-voice-tip">
          <PhosphorIcon className="bi bi-info-circle" />
          Record yourself describing what you want to create. We'll transcribe and refine it into a ready-to-use prompt automatically.
        </div>

        <div className="ms-voice-recorder-wrap">
          <VoiceRecorder onTranscription={bench.receiveTranscript} />
        </div>

        {transcript && output && (
          <>
            <div className="ms-voice-results">
              <div className="ms-result">
                <div className="ms-result-header">
                  <span className="ms-result-title"><PhosphorIcon className="bi bi-file-text" /> Transcript</span>
                </div>
                <div className="ms-result-body ms-result-body--prose">{transcript}</div>
              </div>
              <div className="ms-result ms-result--enhanced">
                <div className="ms-result-header ms-result-header--enhanced">
                  <span className="ms-result-title"><PhosphorIcon className="bi bi-stars" /> Enhanced Prompt</span>
                  <DraftActions tools={tools} text={output} category="Voice Prompt" name={transcript.slice(0, 60) || 'Voice Prompt'} copyLabel="Copy" />
                </div>
                <div className="ms-result-body ms-result-body--prose ms-result-body--green">{output}</div>
              </div>
            </div>
            <QuickRefinements tools={tools} bench={bench} />
          </>
        )}
      </div>
    </div>
  )
}
