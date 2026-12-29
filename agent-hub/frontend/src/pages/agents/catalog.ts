// What an agent can be built from: tools with their permission levels, and the template gallery.

export const PERMISSION_LABELS: Record<string, { label: string; color: string }> = {
  always_allow: { label: 'Allow',   color: '#16a34a' },
  confirm:      { label: 'Confirm', color: '#d97706' },
  deny:         { label: 'Deny',    color: '#dc2626' },
}

export const TOOLS = [
  { id: 'web_search',   label: 'Web Search',   icon: 'bi-search',          desc: 'Search the web for up-to-date information' },
  { id: 'http_request', label: 'HTTP Request',  icon: 'bi-globe',           desc: 'Make GET/POST requests to external APIs' },
  { id: 'run_prompt',   label: 'Run Prompt',    icon: 'bi-chat-square-text',desc: 'Invoke a saved prompt by ID' },
  { id: 'run_chain',    label: 'Run Chain',     icon: 'bi-diagram-3',       desc: 'Execute a saved workflow chain' },
  { id: 'run_agent',    label: 'Run Agent',     icon: 'bi-robot',           desc: 'Delegate to another installed agent' },
  { id: 'send_email',   label: 'Send Email',    icon: 'bi-envelope',        desc: 'Email results to any address' },
  { id: 'memory_read',  label: 'Memory Read',   icon: 'bi-journal-text',    desc: 'Read stored memories for context' },
  { id: 'memory_write', label: 'Memory Write',  icon: 'bi-journal-plus',    desc: 'Persist facts to user memory' },
  { id: 'knowledge_lookup', label: 'Knowledge Lookup', icon: 'bi-book', desc: 'Search configured files, URLs, or notes' },
  { id: 'microsoft_teams_message', label: 'Teams Action', icon: 'bi-microsoft-teams', desc: 'Prepare a Microsoft Teams message action' },
  { id: 'microsoft_outlook_draft', label: 'Outlook Draft', icon: 'bi-envelope-paper', desc: 'Prepare an Outlook draft email' },
  { id: 'microsoft_excel_write', label: 'Excel Update', icon: 'bi-file-earmark-spreadsheet', desc: 'Prepare an Excel row update' },
  { id: 'microsoft_sharepoint_search', label: 'SharePoint Search', icon: 'bi-folder-symlink', desc: 'Search SharePoint knowledge sources' },
  { id: 'power_automate_flow', label: 'Power Automate', icon: 'bi-lightning-charge', desc: 'Trigger a Power Automate flow payload' },
]

/** Icon class of a tool, with a generic fallback for unknown ones. */
export function toolIcon(id: string): string {
  return TOOLS.find(tool => tool.id === id)?.icon ?? 'bi-gear'
}

export const TEMPLATES = [
  { icon: 'bi-search', name: 'Web Research Assistant', description: 'Researches any topic online and delivers a concise summary with sources.', category: 'Research', instructions: 'You are a research assistant. When given a topic, search the web for current information, synthesise the key findings, and present a clear summary with the most important points. Always cite your sources.', enabledTools: ['web_search'], temperature: 0.3, maxIterations: 5 },
  { icon: 'bi-newspaper', name: 'Daily News Briefing', description: 'Searches and summarises top news on any topic for your daily digest.', category: 'Monitoring', instructions: 'You are a news briefing assistant. Search for the latest news on the given topic, identify the 5 most important stories, and write a concise briefing. Include publication dates and source names.', enabledTools: ['web_search'], temperature: 0.4, maxIterations: 4 },
  { icon: 'bi-graph-up-arrow', name: 'Market Research Report', description: 'Deep-dives into any market, industry, or company with competitive analysis.', category: 'Research', instructions: 'You are a market research analyst. Search for information about the given market or company, analyse key trends, competitors, opportunities and threats, and produce a structured report with an executive summary.', enabledTools: ['web_search'], temperature: 0.3, maxIterations: 6 },
  { icon: 'bi-buildings', name: 'Competitor Monitor', description: 'Tracks what competitors are doing with automated weekly intelligence.', category: 'Monitoring', instructions: 'You are a competitive intelligence analyst. Search for recent news, product updates, pricing changes, and announcements from the specified competitor. Highlight anything that could impact our business and recommend responses.', enabledTools: ['web_search'], temperature: 0.3, maxIterations: 5 },
  { icon: 'bi-pencil-square', name: 'Blog Post Writer', description: 'Researches a topic and writes a well-structured, SEO-optimised blog post.', category: 'Writing', instructions: 'You are a content writer. Research the given topic thoroughly, then write an engaging, well-structured blog post with a compelling headline, introduction, body sections with subheadings, and a conclusion. Optimise for readability and SEO.', enabledTools: ['web_search'], temperature: 0.7, maxIterations: 4 },
  { icon: 'bi-lightbulb', name: 'Brainstorm Partner', description: 'Generates creative ideas and explores innovative angles on any subject.', category: 'Productivity', instructions: 'You are a creative brainstorming partner. When given a topic or challenge, generate diverse, innovative ideas across multiple angles. Think laterally, challenge assumptions, and provide concrete examples for each idea.', enabledTools: [], temperature: 0.9, maxIterations: 3 },
  { icon: 'bi-bar-chart-line', name: 'Industry Trends Analyst', description: 'Tracks emerging trends in any industry with weekly AI-generated analysis.', category: 'Research', instructions: 'You are an industry analyst. Search for the latest trends, technologies, and developments in the specified industry. Identify emerging patterns, rank them by impact potential, and explain their implications for businesses operating in this space.', enabledTools: ['web_search'], temperature: 0.4, maxIterations: 5 },
  { icon: 'bi-people', name: 'Customer Support Agent', description: 'Handles customer queries professionally using your knowledge base via HTTP.', category: 'Support', instructions: 'You are a professional customer support agent. Answer customer questions clearly and helpfully. If you need to look up specific information, use HTTP requests to check the knowledge base. Always be polite, empathetic, and solution-focused.', enabledTools: ['http_request'], temperature: 0.5, maxIterations: 4 },
  { icon: 'bi-beaker', name: 'Technical Researcher', description: 'Searches documentation, GitHub, and tech sources to answer deep technical questions.', category: 'Research', instructions: 'You are a technical research assistant specialising in software, APIs, and emerging technologies. Search for authoritative technical sources, official documentation, and community discussions to answer technical questions with precision.', enabledTools: ['web_search', 'http_request'], temperature: 0.2, maxIterations: 7 },
]

export type AgentTemplate = typeof TEMPLATES[number]

export const TEMPLATE_CATEGORIES = ['All', 'Research', 'Monitoring', 'Writing', 'Productivity', 'Support']
