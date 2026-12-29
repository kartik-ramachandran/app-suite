import { Fragment } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { WizardStep } from './types'

const STEPS: { step: WizardStep; label: string }[] = [
  { step: 1, label: 'Describe' },
  { step: 2, label: 'Persona' },
  { step: 3, label: 'Goals' },
  { step: 4, label: 'Prompt' },
]

/** The numbered progress row; steps whose input is missing are dimmed and not clickable. */
export default function StepIndicator({ step, canOpen, onStep }: {
  step: WizardStep
  canOpen: (step: WizardStep) => boolean
  onStep: (step: WizardStep) => void
}) {
  return (
    <div className="mobile-prompt-builder-steps" style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', marginBottom: '2.5rem', paddingTop: '0.5rem' }}>
      {STEPS.map(({ step: n, label }) => {
        const open = canOpen(n)
        const reached = step >= n
        return (
          <Fragment key={n}>
            {n > 1 && (
              <div style={{ height: '2px', width: '5rem', background: reached ? 'var(--pg-accent)' : 'var(--pg-border)', margin: '0 1rem', marginBottom: '1.25rem' }} />
            )}
            <div
              style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: '0.375rem', cursor: open ? 'pointer' : 'default', opacity: open ? 1 : 0.5 }}
              onClick={() => { if (open) onStep(n) }}
            >
              <div style={{ width: '2.25rem', height: '2.25rem', borderRadius: '50%', background: reached ? 'var(--pg-accent)' : 'var(--pg-border)', color: reached ? 'white' : 'var(--pg-text-light)', display: 'flex', alignItems: 'center', justifyContent: 'center', fontSize: '0.9rem', fontWeight: 600 }}>
                {step > n ? <PhosphorIcon className="bi bi-check-lg"></PhosphorIcon> : n}
              </div>
              <span style={{ fontSize: '0.75rem', color: reached ? 'var(--pg-accent)' : 'var(--pg-text-light)', fontWeight: step === n ? 600 : 400 }}>{label}</span>
            </div>
          </Fragment>
        )
      })}
    </div>
  )
}
