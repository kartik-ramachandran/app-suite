// The Agent Stage (the floating office character and the "office, as
// imagined" pop-up) is switched off in the desktop apps: it added nothing
// on a desktop, and every page keeps its own controls. Pages still pass their
// props, so this keeps the same shape and draws nothing. Colony, whose office
// floor is the app itself, uses GameField directly and is unaffected.
import type { FieldAction, FieldModel } from './types'

export interface AgentStageProps {
  model: FieldModel
  pageKey: string
  actions?: FieldAction[]
  height?: number
}

export default function AgentStage(_props: AgentStageProps) {
  return null
}
