import { bubble } from '../../gamefield'
import type { FieldModel } from '../../gamefield'
import type { Agent, AgentTab } from './types'
import type { A2A } from './useA2A'
import type { AgentRun } from './useAgentRun'

/**
 * Gamefield: your saved agents at their desks, plus a tool bench for each call
 * the agent currently running has made.
 */
export function agentsField(
  agents: Agent[],
  tab: AgentTab,
  { runningId, input, output, steps }: Pick<AgentRun, 'runningId' | 'input' | 'output' | 'steps'>,
  a2a: Pick<A2A, 'running' | 'result'>,
): FieldModel {
  const running = runningId != null || a2a.running
  const benches = steps
    .filter(step => step.type === 'tool_call' || step.type === 'tool_result')
    .slice(0, 8)
    .map((step, i) => ({
      id: `step-${i}`,
      name: step.toolName || 'tool',
      role: 'tool bench',
      status: (step.type === 'tool_result' ? 'done' : 'working') as 'done' | 'working',
      detail: bubble(step.toolOutput || step.toolInput),
      output: step.toolOutput || step.toolInput,
    }))

  return {
    title: 'Agents',
    subtitle: `${agents.length} saved`,
    running,
    agents: [
      ...agents.slice(0, 12).map(a => {
        const working = runningId === a.id
        return {
          id: `agent-${a.id}`,
          name: a.name,
          role: a.model || 'agent',
          status: (working ? 'working' : 'idle') as 'working' | 'idle',
          detail: working ? bubble(input) || 'Working the input…' : undefined,
          output: working ? output : undefined,
        }
      }),
      ...benches,
      {
        id: 'floor',
        name: 'Floor Lead',
        role: tab === 'a2a' ? 'agent-to-agent' : tab,
        status: running ? 'working' : output || a2a.result ? 'done' : 'idle',
        detail: bubble(a2a.result || output),
        output: a2a.result || output || undefined,
        boss: true,
      },
    ],
    messages: benches.map(b => ({ id: `bench-${b.id}`, from: 'floor', to: b.id })),
    events: steps.slice(-15).map((step, i) => ({
      id: `rs-${i}`,
      text: bubble(step.toolName ? `${step.toolName}: ${step.toolInput ?? ''}` : step.content, 90) || step.type,
      tone: step.type === 'error' ? 'bad' as const : step.type === 'output' ? 'good' as const : 'info' as const,
    })),
  }
}
