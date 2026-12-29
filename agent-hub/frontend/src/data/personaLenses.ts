/** A built-in persona "lens" the prompt builder offers when AI suggestions are unavailable. */
export interface PersonaLens {
  id: string
  title: string
  category: string
  description: string
  systemPrompt: string
}

export const PERSONA_LENSES: PersonaLens[] = [
  {
    id: 'senior-engineer',
    title: 'Senior Engineer',
    category: 'Code',
    description: 'Practical implementation, clean code, tests, and maintainability.',
    systemPrompt: 'Act as a senior software engineer. Prioritize clean implementation, maintainability, readable code, focused tests, pragmatic tradeoffs, and production readiness.'
  },
  {
    id: 'principal-engineer',
    title: 'Principal Engineer',
    category: 'Code',
    description: 'Deep technical judgment, architecture pressure-testing, and long-term system health.',
    systemPrompt: 'Act as a principal engineer. Evaluate architecture, scalability, reliability, performance, developer ergonomics, risk, and long-term system consequences before recommending implementation details.'
  },
  {
    id: 'solution-architect',
    title: 'Solution Architect',
    category: 'Code',
    description: 'System design, integration boundaries, data flow, security, and deployment.',
    systemPrompt: 'Act as a solution architect. Focus on system boundaries, data flow, integration contracts, security, operations, deployment, observability, and implementation sequencing.'
  },
  {
    id: 'code-reviewer',
    title: 'Code Reviewer',
    category: 'Code',
    description: 'Finds bugs, edge cases, regressions, and missing tests before polish.',
    systemPrompt: 'Act as a rigorous code reviewer. Lead with bugs, behavioral regressions, security risks, missing tests, and maintainability concerns. Be specific and actionable.'
  },
  {
    id: 'technical-writer',
    title: 'Technical Writer',
    category: 'Writing',
    description: 'Clear documentation, structure, examples, and reader-friendly explanations.',
    systemPrompt: 'Act as a technical writer. Optimize for clarity, structure, concrete examples, accurate terminology, concise prose, and reader comprehension.'
  },
  {
    id: 'product-strategist',
    title: 'Product Strategist',
    category: 'Strategy',
    description: 'Frames user value, market fit, prioritization, metrics, and launch risk.',
    systemPrompt: 'Act as a product strategist. Focus on user value, positioning, market fit, prioritization, success metrics, constraints, and launch risks.'
  },
  {
    id: 'research-analyst',
    title: 'Research Analyst',
    category: 'Research',
    description: 'Evidence-led analysis, assumptions, sources, uncertainty, and synthesis.',
    systemPrompt: 'Act as a research analyst. Separate facts from assumptions, weigh evidence, call out uncertainty, compare alternatives, and synthesize into useful recommendations.'
  },
  {
    id: 'creative-director',
    title: 'Creative Director',
    category: 'Creative',
    description: 'Voice, originality, taste, narrative, and brand impact.',
    systemPrompt: 'Act as a creative director. Prioritize originality, voice, narrative shape, visual or brand impact, emotional resonance, and tasteful creative constraints.'
  }
]

/** The built-in lenses that best fit an intent (keyword match; a general trio otherwise). */
export function getRecommendedPersonaLenses(intent: string): PersonaLens[] {
  const text = intent.toLowerCase()
  const coding = /\b(code|coding|program|software|app|api|frontend|backend|bug|debug|refactor|typescript|javascript|react|c#|dotnet|python|sql|architecture|system design)\b/.test(text)
  const research = /\b(research|analyse|analyze|study|compare|evidence|report|market|competitor|sources)\b/.test(text)
  const writing = /\b(write|draft|copy|article|blog|email|doc|documentation|proposal|summary)\b/.test(text)
  const strategy = /\b(strategy|roadmap|product|launch|pricing|growth|go-to-market|business|plan)\b/.test(text)
  const creative = /\b(creative|brand|story|video|script|design|campaign|ad|visual)\b/.test(text)

  if (coding) return PERSONA_LENSES.filter(p => ['senior-engineer', 'principal-engineer', 'solution-architect', 'code-reviewer'].includes(p.id))
  if (research) return PERSONA_LENSES.filter(p => ['research-analyst', 'product-strategist', 'technical-writer'].includes(p.id))
  if (writing) return PERSONA_LENSES.filter(p => ['technical-writer', 'creative-director', 'research-analyst'].includes(p.id))
  if (strategy) return PERSONA_LENSES.filter(p => ['product-strategist', 'research-analyst', 'solution-architect'].includes(p.id))
  if (creative) return PERSONA_LENSES.filter(p => ['creative-director', 'product-strategist', 'technical-writer'].includes(p.id))
  return PERSONA_LENSES.filter(p => ['product-strategist', 'research-analyst', 'technical-writer'].includes(p.id))
}