// Shapes shared by the agent chat's hooks and components.

export interface Session {
  sessionId: string
  title: string
  updatedAt: string
  messageCount: number
}

export interface Message {
  id?: number
  role: 'user' | 'assistant'
  content: string
  createdAt?: string
  streaming?: boolean
  savedPromptId?: string
}

/** A Signal recording that can be attached as context. */
export interface Recording {
  sessionId: string
  sourceLabel: string
  updatedAt: string
  tools: string[]
}
