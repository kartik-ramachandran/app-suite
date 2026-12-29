import { bubble } from '../../gamefield'
import type { FieldModel } from '../../gamefield'
import type { MediaTab } from './options'

export interface BenchActivity {
  id: MediaTab
  name: string
  role: string
  busy: boolean
  output: string
}

/** Gamefield: three benches — stills, motion and voice — under a studio lead. */
export function mediaField(benches: BenchActivity[], activeTab: MediaTab, style: string): FieldModel {
  const desks = benches.map(b => ({
    id: b.id,
    name: b.name,
    role: b.role,
    status: (b.busy ? 'working' : b.output ? 'done' : 'idle') as 'working' | 'done' | 'idle',
    detail: b.busy ? 'Drafting the prompt…' : bubble(b.output),
    output: b.output || undefined,
  }))
  const done = desks.filter(d => d.status === 'done')
  const busy = benches.some(b => b.busy)

  return {
    title: 'Media Studio',
    subtitle: `${activeTab} bench open`,
    running: busy,
    agents: [
      ...desks,
      {
        id: 'lead',
        name: 'Studio Lead',
        role: style,
        status: busy ? 'working' : done.length > 0 ? 'done' : 'idle',
        detail: busy ? 'Keeping the benches fed.' : undefined,
        boss: true,
      },
    ],
    messages: done.map(d => ({ id: `up-${d.id}`, from: d.id, to: 'lead' })),
    events: done.map(d => ({ id: `ev-${d.id}`, text: `${d.name} bench has a draft ready.`, tone: 'good' as const })),
  }
}
