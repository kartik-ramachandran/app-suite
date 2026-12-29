// The modules the chat can create records in: their starter forms, trigger words and links.

export const SUGGESTED = [
  'Create an agent for triaging customer support emails',
  'Schedule a daily job that summarises new prompt ideas',
  'Draft a persona for a concise technical writing assistant',
  'Generate a research brief about AI workflow automation',
]

export const INTENT_WORDS = ['show', 'select', 'choose', 'pick', 'list', 'configure', 'run', 'schedule', 'generate', 'create', 'draft', 'prepare', 'produce', 'make', 'need', 'want']

const MODULE_FORM_PREFIX = '[[agent-chat:module-form:'
const MODULE_FORM_SUFFIX = ']]'

export const MODULE_FORM_CONFIG: Record<string, {
  icon: string
  title: string
  description: string
  placeholder: string
  actionLabel: string
  buildMessage: (value: string) => string
}> = {
  Prompt: {
    icon: 'bi-pencil-square',
    title: 'Create a prompt',
    description: "Tell me what the prompt should help with, and I'll create a reusable draft in Prompt Builder.",
    placeholder: 'Example: summarising customer interview notes into product insights',
    actionLabel: 'Create prompt',
    buildMessage: value => `Create a prompt for ${value}`,
  },
  'Invoice Agent': {
    icon: 'bi-receipt',
    title: 'Analyse an invoice or receipt',
    description: 'Tell me what financial document this is and what you want extracted or summarised.',
    placeholder: 'Example: bank statement and summarise spending, category totals, and 50/30/20 breakdown',
    actionLabel: 'Analyse financial document',
    buildMessage: value => `Analyse this ${value}`,
  },
  'Media Studio': {
    icon: 'bi-image',
    title: 'Create a media prompt',
    description: 'Tell me the subject, format, style, platform, and any constraints for the image, video, voice, or script prompt.',
    placeholder: 'Example: hero image for a SaaS launch, clean studio lighting, LinkedIn ad, no text in image',
    actionLabel: 'Create media prompt',
    buildMessage: value => `Generate a media prompt for ${value}`,
  },
  Agents: {
    icon: 'bi-send',
    title: 'Create an agent',
    description: "Tell me the agent's job, users, tools, guardrails, inputs, outputs, and handoff behaviour.",
    placeholder: 'Example: customer support triage agent that classifies urgency, suggests replies, and escalates billing issues',
    actionLabel: 'Create agent',
    buildMessage: value => `Create an agent for ${value}`,
  },
  Personas: {
    icon: 'bi-person-badge',
    title: 'Create a persona',
    description: 'Tell me the role, tone, expertise, audience, and communication style this persona should maintain.',
    placeholder: 'Example: direct UX reviewer for SaaS dashboards, concise tone, prioritises accessibility and workflow clarity',
    actionLabel: 'Create persona',
    buildMessage: value => `Draft a persona for ${value}`,
  },
  Marketplace: {
    icon: 'bi-shop',
    title: 'Create a marketplace draft',
    description: 'Tell me who the public prompt is for, the task it solves, inputs it needs, and what a good output looks like.',
    placeholder: 'Example: public prompt for SaaS onboarding emails with product, audience, tone, and CTA variables',
    actionLabel: 'Create marketplace draft',
    buildMessage: value => `Create marketplace prompt for ${value}`,
  },
  Jobs: {
    icon: 'bi-calendar-event',
    title: 'Create a scheduled job',
    description: 'Tell me what should run, how often, what inputs it uses, and where the result should go.',
    placeholder: 'Example: weekly summary of new prompt ideas every Monday morning with highlights and next actions',
    actionLabel: 'Create job',
    buildMessage: value => `Schedule a job to ${value}`,
  },
  Research: {
    icon: 'bi-search',
    title: 'Create a research brief',
    description: "Tell me the topic, audience, time horizon, decision you're supporting, and any constraints.",
    placeholder: 'Example: AI workflow automation trends for SMB operations teams over the next 12 months',
    actionLabel: 'Create research brief',
    buildMessage: value => `Generate research brief about ${value}`,
  },
  Calendar: {
    icon: 'bi-calendar-event',
    title: 'Plan a schedule or meeting',
    description: 'Tell me what you need to plan — a meeting, a daily schedule, or a time-blocked work session.',
    placeholder: 'Example: plan my Tuesday with 3 deep focus blocks and 2 short meetings',
    actionLabel: 'Plan it',
    buildMessage: value => `Help me plan: ${value}`,
  },
  'Finance Bot': {
    icon: 'bi-currency-dollar',
    title: 'Analyse a financial document',
    description: 'Tell me what financial document you have and what you want to understand about it.',
    placeholder: 'Example: my bank statement for July — summarise spending categories and flag subscriptions',
    actionLabel: 'Open Finance Bot',
    buildMessage: value => `Analyse my financial document: ${value}`,
  },
  'Career Bot': {
    icon: 'bi-briefcase',
    title: 'Get career help',
    description: 'Tell me what you need — interview prep, resume rewrite, or a professional email reply.',
    placeholder: 'Example: practice interview for a Product Manager role at a Series B startup',
    actionLabel: 'Open Career Bot',
    buildMessage: value => `Help me with my career: ${value}`,
  },
  'Lifestyle Bot': {
    icon: 'bi-globe2',
    title: 'Plan travel, home, or life',
    description: 'Tell me what you need — travel itinerary, renovation advice, contract summary, or life clarity.',
    placeholder: 'Example: 7-day trip to Japan, vegetarian, budget $2,000, direct flights from Sydney',
    actionLabel: 'Open Lifestyle Bot',
    buildMessage: value => `Help me with: ${value}`,
  },
}

/** The content of a chat message that is shown as a module's starter form. */
export function moduleFormMarker(title: string) {
  return `${MODULE_FORM_PREFIX}${title}${MODULE_FORM_SUFFIX}`
}

/** The module whose form a message stands for, or null for an ordinary message. */
export function getModuleFormTitle(content: string) {
  if (!content.startsWith(MODULE_FORM_PREFIX) || !content.endsWith(MODULE_FORM_SUFFIX)) return null
  const title = content.slice(MODULE_FORM_PREFIX.length, -MODULE_FORM_SUFFIX.length)
  return MODULE_FORM_CONFIG[title] ? title : null
}

export const CHAT_MODULE_TRIGGERS = [
  {
    title: 'Prompt',
    subtitle: 'Create reusable prompt drafts',
    words: ['prompt', 'prompts', 'prompt builder', 'template', 'system prompt', 'instruction', 'variables'],
  },
  {
    title: 'Invoice Agent',
    subtitle: 'Analyse documents, spending, debt scenarios, and budgeting breakdowns',
    words: ['receipt', 'invoice', 'bank statement', 'document', 'pdf', 'analyse', 'extract', 'expenses', 'debt payoff', 'snowball', 'avalanche', 'extra payment', '50/30/20', 'what-if'],
  },
  {
    title: 'Media Studio',
    subtitle: 'Create image, video, or voice prompt drafts',
    example: 'Generate a media prompt for a product launch visual',
    words: ['media', 'image', 'video', 'voice', 'dall-e', 'midjourney', 'stable diffusion', 'script'],
  },
  {
    title: 'Agents',
    subtitle: 'Create autonomous agent blueprints',
    example: 'Create an agent for customer support triage',
    words: ['agent', 'agents', 'autonomous', 'tool', 'tools', 'run agent', 'assistant agent'],
  },
  {
    title: 'Personas',
    subtitle: 'Create reusable AI personalities',
    example: 'Draft a persona for a direct UX reviewer',
    words: ['persona', 'personas', 'personality', 'tone', 'character', 'role', 'voice'],
  },
  {
    title: 'Marketplace',
    subtitle: 'Create public prompt drafts',
    example: 'Create marketplace prompt for SaaS onboarding emails',
    words: ['marketplace', 'public prompt', 'publish', 'listing', 'template', 'community prompt'],
  },
  {
    title: 'Jobs',
    subtitle: 'Create scheduled background work',
    example: 'Schedule a daily job to summarise prompt ideas',
    words: ['job', 'jobs', 'schedule', 'scheduled job', 'automation', 'daily', 'weekly', 'monthly'],
  },
  {
    title: 'Research',
    subtitle: 'Prepare research scenarios',
    example: 'Generate research brief about AI workflow automation',
    words: ['research', 'brief', 'scenario', 'analysis', 'forecast', 'trend', 'investigate'],
  },
  {
    title: 'Calendar',
    subtitle: 'Plan events, meetings, and daily schedules',
    example: 'Plan my day with 3 deep focus blocks',
    words: ['calendar', 'meeting', 'schedule', 'event', 'agenda', 'time block', 'plan my day'],
  },
  {
    title: 'Finance Bot',
    subtitle: 'Analyse financial docs with MoneyDoc AI, StatementIQ, LoanIQ, and more',
    example: 'Analyse my bank statement for spending patterns',
    words: ['bank statement', 'receipt', 'invoice', 'loan', 'cashflow', 'tax', 'spending', 'transactions', 'balance sheet'],
  },
  {
    title: 'Career Bot',
    subtitle: 'Interview coaching, resume writing, and email replies',
    example: 'Practice for an AI Solution Architect interview',
    words: ['interview', 'resume', 'cv', 'cover letter', 'email reply', 'job application', 'career'],
  },
  {
    title: 'Lifestyle Bot',
    subtitle: 'Travel planning, home improvement, legal summaries, and life clarity',
    example: 'Plan a 7-day trip to Japan on a budget',
    words: ['travel', 'trip', 'itinerary', 'home improvement', 'renovation', 'contract', 'tenancy', 'work stress', 'office politics', 'decision clarity'],
  },
]

export const ALL_MODULE_LINKS = [
  { label: 'Prompts', path: '/prompts', icon: 'bi-pencil-square' },
  { label: 'Agents', path: '/agents', icon: 'bi-robot' },
  { label: 'Bot Agents', path: '/bot-agents', icon: 'bi-chat-heart' },
  { label: 'Calendar', path: '/calendar', icon: 'bi-calendar-event' },
  { label: 'Invoice Agent', path: '/invoice-agent', icon: 'bi-receipt' },
  { label: 'Doc Agent', path: '/pdf-tools', icon: 'bi-file-earmark-pdf' },
  { label: 'Research', path: '/research', icon: 'bi-search' },
  { label: 'Media Studio', path: '/media-studio', icon: 'bi-image' },
  { label: 'Chains', path: '/chains', icon: 'bi-diagram-3' },
  { label: 'Personas', path: '/personas', icon: 'bi-person-badge' },
  { label: 'Marketplace', path: '/marketplace', icon: 'bi-shop' },
  { label: 'Jobs', path: '/jobs', icon: 'bi-calendar2-check' },
  { label: 'Swarm', path: '/swarm', icon: 'bi-grid-3x3' },
  { label: 'Coordinator', path: '/coordinator', icon: 'bi-diagram-2' },
]
