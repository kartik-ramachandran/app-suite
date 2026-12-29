// The bot catalogue shown on /bots and the Features page.
export interface BotConfig {
  id: string
  name: string
  emoji: string
  tagline: string
  description: string
  category: string
  acceptsFiles: boolean
  suggested: string[]
}

export const BOT_AGENTS: BotConfig[] = [
  // Finance
  {
    id: 'finance-lens',
    name: 'Finance Lens',
    emoji: 'bi-bar-chart-line',
    tagline: 'Finance document analysis',
    description: 'Read balance sheets, P&L, and cash flow statements. Extract KPIs, flag anomalies, and compare periods.',
    category: 'Finance',
    acceptsFiles: true,
    suggested: ['Analyse this balance sheet', 'Compare Q1 vs Q2 revenue', 'What are the main cost drivers?'],
  },
  {
    id: 'money-doc',
    name: 'MoneyDoc AI',
    emoji: 'bi-card',
    tagline: 'Bank statements, receipts & invoices',
    description: 'Upload any financial document. Get structured summaries with spending categories and transaction tables.',
    category: 'Finance',
    acceptsFiles: true,
    suggested: ['Summarise my bank statement', 'Categorise these transactions', 'How much did I spend on food?'],
  },
  {
    id: 'statement-iq',
    name: 'StatementIQ',
    emoji: 'bi-bank',
    tagline: 'Bank & credit card intelligence',
    description: 'Deep-dive into transaction history. Spot patterns, recurring charges, and anomalies across statements.',
    category: 'Finance',
    acceptsFiles: true,
    suggested: ['Find all recurring subscriptions', 'What are my top 5 spending categories?', 'Flag any unusual transactions'],
  },
  {
    id: 'receipt-iq',
    name: 'ReceiptIQ',
    emoji: 'bi-receipt',
    tagline: 'Receipt & invoice extraction',
    description: 'Extract every line item, total, tax amount, vendor, and date from receipts and invoices instantly.',
    category: 'Finance',
    acceptsFiles: true,
    suggested: ['Extract all line items', 'What is the tax breakdown?', 'List all vendors and amounts'],
  },
  {
    id: 'loan-iq',
    name: 'LoanIQ',
    emoji: 'bi-house',
    tagline: 'Loan & repayment analysis',
    description: 'Repayment schedules, snowball vs avalanche comparisons, and extra payment scenarios — all as educational data.',
    category: 'Finance',
    acceptsFiles: true,
    suggested: ['Show snowball vs avalanche for my debts', 'How much interest if I pay $200 extra/month?', 'When will I be debt free?'],
  },
  {
    id: 'tax-prep',
    name: 'TaxPrep AI',
    emoji: 'bi-files',
    tagline: 'Tax document organisation',
    description: 'Upload tax returns and payslips. Extract deductible categories and summarise key numbers clearly.',
    category: 'Finance',
    acceptsFiles: true,
    suggested: ['Extract my deductible categories', 'Summarise my income sources', 'What PAYE was deducted?'],
  },
  {
    id: 'cashflow-copilot',
    name: 'Cashflow Copilot',
    emoji: 'bi-graph-up-arrow',
    tagline: 'Monthly finance summary',
    description: 'Summarise income vs expenses, calculate savings rate, and get 50/30/20 framework breakdowns.',
    category: 'Finance',
    acceptsFiles: true,
    suggested: ['Give me a 50/30/20 breakdown', 'What is my monthly savings rate?', 'Summarise last month\'s cashflow'],
  },
  // Productivity
  {
    id: 'calendar-bot',
    name: 'Calendar Bot',
    emoji: 'bi-calendar',
    tagline: 'Scheduling & daily planning',
    description: 'Plan meetings, prioritise your day, draft agendas, and manage time blocks conversationally.',
    category: 'Productivity',
    acceptsFiles: true,
    suggested: ['Plan my day with 3 focus blocks', 'Draft an agenda for a 1-hour team meeting', 'I have 5 tasks — help me prioritise'],
  },
  {
    id: 'email-reply',
    name: 'Email Reply Bot',
    emoji: 'bi-envelope',
    tagline: 'Professional email replies',
    description: 'Paste an email and get a polished, ready-to-send reply — formal, friendly, assertive, or apologetic.',
    category: 'Productivity',
    acceptsFiles: true,
    suggested: ['Reply to this email professionally', 'Write a polite follow-up', 'Decline this meeting politely'],
  },
  {
    id: 'resume-bot',
    name: 'Resume Bot',
    emoji: 'bi-file-earmark-text',
    tagline: 'Resume & cover letters',
    description: 'Rewrite bullets to be impact-driven, tailor CVs to job descriptions, and write compelling cover letters.',
    category: 'Productivity',
    acceptsFiles: true,
    suggested: ['Rewrite my resume bullets', 'Tailor my CV to this job description', 'Write a cover letter for this role'],
  },
  {
    id: 'interview-coach',
    name: 'Interview Coach',
    emoji: 'bi-bullseye',
    tagline: 'Role-specific interview prep',
    description: 'Practice for Solution Architect, PM, Cloud Engineer, or any role. STAR method coaching and feedback.',
    category: 'Productivity',
    acceptsFiles: true,
    suggested: ['Practice for AI Solution Architect interview', 'Mock interview for Product Manager role', 'Give me STAR method coaching'],
  },
  // Lifestyle
  {
    id: 'home-improvement',
    name: 'Home Improvement Bot',
    emoji: 'bi-house-heart',
    tagline: 'Renovation value advice',
    description: 'Describe or upload photos of your home. Get improvement suggestions ranked by ROI and budget tier.',
    category: 'Lifestyle',
    acceptsFiles: true,
    suggested: ['What renovations add the most value?', 'Best improvements under $5,000', 'What should I do before selling?'],
  },
  {
    id: 'gita-guide',
    name: 'Life Clarity Coach',
    emoji: 'bi-compass',
    tagline: 'Work, stress & decision clarity',
    description: 'Grounded help for work pressure, office politics, relationships, stress, and hard decisions.',
    category: 'Lifestyle',
    acceptsFiles: true,
    suggested: ['I feel overwhelmed with work', 'How do I handle office politics?', 'Help me make an important decision'],
  },
  // Legal & Travel
  {
    id: 'legal-summary',
    name: 'Legal Summary Bot',
    emoji: 'bi-bank',
    tagline: 'Plain-English legal docs',
    description: 'Upload contracts, tenancy agreements, or employment letters. Explains clauses and flags unusual terms.',
    category: 'Legal & Travel',
    acceptsFiles: true,
    suggested: ['What does this tenancy agreement say?', 'Are there any red flags in this contract?', 'Explain this employment clause'],
  },
  {
    id: 'travel-planner',
    name: 'Travel Planner Bot',
    emoji: 'bi-airplane',
    tagline: 'Trips, tickets, weather & local picks',
    description: 'Upload your flight ticket or hotel booking and get a full plan — day-by-day, weather-based packing, dietary-aware food, and live local picks. Confirm plans and add them straight to your calendar.',
    category: 'Legal & Travel',
    acceptsFiles: true,
    suggested: ['Plan my trip from this ticket (attach it)', 'Christchurch in July — what to pack and eat', 'Vegetarian food near my hotel', 'Add my confirmed flights to my calendar'],
  },
]
