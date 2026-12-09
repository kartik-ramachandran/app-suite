// "Let's get you started": the guided first run for people new to AI.
//
//   1. Choose how to connect — Claude on this computer, an AI service with a
//      key, or free on this computer with Ollama — each with what it needs and
//      what it costs, and what Atrium already found installed.
//   2. Follow the steps for that choice only, with links, examples and
//      "Where do I find this?".
//   3. Test the connection with a real tiny request; failures in everyday words
//      with the next thing to do. Settings are saved once it works.
//   4. Open a first app with a quick task that gives a useful result.
//
// Opens by itself on first run, offers "Set up later" at every step, and stays
// available from "Setup & help" in the sidebar. app.js mounts it with its helpers.
window.AtriumSetup = (() => {
  let h = null // helpers from app.js: el, ic, btn, call, toast, guard, showApps, launch, getApps
  let root = null
  let state = null // from setupState
  const flow = { step: 1, choice: null, provider: 'Claude', draft: {}, test: null, testing: false }

  const STEPS = ['Connect', 'Set up', 'Test', 'First app']
  const CHOICES = {
    ClaudeLocal: {
      icon: 'sparkle', title: 'Use Claude on this computer',
      blurb: 'If you have a Claude subscription, Atrium can use the Claude Code app you’re signed in to. No key to copy.',
      needs: 'Claude Code installed and signed in with your Claude account.',
      cost: 'Included in your Claude Pro or Max plan — nothing extra per use.',
    },
    Key: {
      icon: 'key', title: 'Connect an AI service with a key',
      blurb: 'Paste a key from Claude (Anthropic), OpenAI or Azure OpenAI. Works on any computer.',
      needs: 'An account with one of those services and an API key from it.',
      cost: 'Pay for what you use — typically a few cents per task. The service bills you directly.',
    },
    Ollama: {
      icon: 'cpu', title: 'Free, on this computer (Ollama)',
      blurb: 'Run an AI model on your own computer. Nothing leaves it and nothing is charged.',
      needs: 'The free Ollama app and a downloaded model (a few GB). Best on a recent computer.',
      cost: 'Free. Answers are slower and simpler than the cloud services.',
    },
  }
  const PROVIDERS = {
    Claude: {
      label: 'Claude', fields: [['anthropicKey', 'API key', 'sk-ant-…', true]],
      where: ['Go to console.anthropic.com and sign in (or create an account).', 'Open Settings → API keys, then “Create key”.', 'Copy the key — it starts with sk-ant- — and paste it here.', 'Add credit under Settings → Billing if your account has none.'],
      link: ['Open the Claude console', 'https://console.anthropic.com/settings/keys'],
    },
    OpenAI: {
      label: 'OpenAI', fields: [['openaiKey', 'API key', 'sk-…', true]],
      where: ['Go to platform.openai.com and sign in.', 'Open “API keys” and choose “Create new secret key”.', 'Copy the key — it starts with sk- — and paste it here.', 'Add credit under Settings → Billing if needed.'],
      link: ['Open your OpenAI keys', 'https://platform.openai.com/api-keys'],
    },
    Azure: {
      label: 'Azure OpenAI', fields: [['azureEndpoint', 'Endpoint', 'https://your-resource.openai.azure.com/'], ['azureKey', 'Key', 'Key 1 from Azure', true], ['azureDeployment', 'Deployment name', 'gpt-4o']],
      where: ['In the Azure portal, open your Azure OpenAI resource.', 'Under “Keys and Endpoint”, copy the Endpoint and Key 1.', 'In Azure AI Foundry → Deployments, copy the name of your model deployment.'],
      link: ['Open the Azure portal', 'https://portal.azure.com'],
    },
  }
  const FIRST_APPS = [
    { slug: 'signature-studio', icon: 'signature', task: 'Design your email signature', how: 'Type your name and job — ten designs appear in about a minute.' },
    { slug: 'pdf-services', icon: 'file-pdf', task: 'Make a scan searchable', how: 'Drop in a scanned PDF and get one you can search and copy from.' },
    { slug: 'kitchen-manager', icon: 'cooking-pot', task: 'Find a recipe from your fridge', how: 'Snap or list what you have, and get dishes you can make tonight.' },
  ]

  function mount(helpers) {
    h = helpers
    root = h.el('div', { class: 'setup-flow hidden', role: 'dialog', 'aria-modal': 'true', 'aria-label': 'Let’s get you started' })
    document.body.append(root)
    document.addEventListener('keydown', e => { if (e.key === 'Escape' && !root.classList.contains('hidden')) later() })
  }

  /** Opens the flow; on first run only if nothing is set up yet. */
  async function open({ firstRun = false } = {}) {
    state = await h.call('setupState').catch(() => null)
    if (!state) return
    if (firstRun && (state.setupDone || state.aiConfigured)) return
    Object.assign(flow, { step: 1, choice: null, test: null, testing: false, draft: {} })
    if (state.localClaude.ready) flow.choice = 'ClaudeLocal'
    else if (state.ollama?.running) flow.choice = 'Ollama'
    root.classList.remove('hidden')
    document.body.classList.add('flow-open')
    await h.leaveApp?.()
    render()
  }

  function close() {
    root.classList.add('hidden')
    document.body.classList.remove('flow-open')
  }
  async function later() {
    await h.call('setupDone', true).catch(() => {})
    close()
    h.toast('You can come back to this any time from “Setup & help”.')
  }

  // ── Rendering ───────────────────────────────────────────────────────────
  function render() {
    const { el, ic, btn } = h
    const steps = el('ol', { class: 'flow-steps' }, ...STEPS.map((s, i) =>
      el('li', { class: i + 1 === flow.step ? 'on' : i + 1 < flow.step ? 'done' : '' },
        el('span', { class: 'flow-num' }, i + 1 < flow.step ? ic('check') : String(i + 1)), s)))
    const body = [step1, step2, step3, step4][flow.step - 1]()
    root.replaceChildren(el('div', { class: 'flow-card' },
      el('div', { class: 'flow-head' },
        el('div', {}, el('h1', {}, 'Let’s get you started'), el('p', {}, 'A few minutes, once. Then every app can use AI.')),
        btn('clock-countdown', 'Set up later', 'neutral', h.guard(later))),
      steps,
      el('div', { class: 'flow-body' }, ...body)))
  }

  function step1() {
    const { el, ic, btn } = h
    const req = state.requirements
    const found = {
      ClaudeLocal: state.localClaude.ready ? ['ok', 'Found — signed in'] : state.localClaude.installed ? ['warn', 'Found — needs sign-in'] : null,
      Ollama: state.ollama?.running ? ['ok', `Found — ${state.ollama.models?.length || 0} model${state.ollama.models?.length === 1 ? '' : 's'}`] : null,
      Key: null,
    }
    return [
      req && !req.ok ? el('div', { class: 'flow-note warn' }, ic('wrench'), el('div', {},
        el('b', {}, 'First, this computer needs a couple of free programs to run the apps: '),
        ...req.missing.map(m => el('button', { type: 'button', class: 'link-btn', onclick: h.guard(() => h.call('openUrl', m.url)) }, ic('download-simple'), m.name)))) : null,
      el('h2', {}, 'How should the apps reach AI?'),
      el('div', { class: 'flow-choices' }, ...Object.entries(CHOICES).map(([id, c]) => el('button', {
        type: 'button', class: `flow-choice${flow.choice === id ? ' on' : ''}`, onclick: () => { flow.choice = id; render() },
      },
        el('span', { class: 'flow-choice-icon' }, ic(c.icon)),
        el('span', { class: 'flow-choice-title' }, c.title, found[id] ? el('em', { class: found[id][0] }, found[id][1]) : null),
        el('span', { class: 'flow-choice-blurb' }, c.blurb),
        el('span', { class: 'flow-fact' }, el('b', {}, 'You need: '), c.needs),
        el('span', { class: 'flow-fact' }, el('b', {}, 'Cost: '), c.cost)))),
      el('div', { class: 'flow-foot' },
        el('span', { class: 'muted small' }, 'Not sure? If you already pay for Claude, pick the first. Otherwise a key is quickest to set up.'),
        btn('arrow-right', 'Continue', 'primary', () => { flow.step = 2; render() }, { disabled: !flow.choice })),
    ].filter(Boolean)
  }

  function step2() {
    const { el, ic, btn } = h
    const back = btn('arrow-left', 'Back', 'neutral', () => { flow.step = 1; render() })
    const next = (enabled = true) => btn('arrow-right', 'Test the connection', 'primary', () => { flow.step = 3; flow.test = null; render(); runTest() }, { disabled: !enabled, id: 'flowNext' })
    const recheck = btn('arrow-clockwise', 'Check again', 'neutral', h.guard(async () => {
      if (flow.choice === 'ClaudeLocal') await h.call('localClaude').catch(() => {})
      state = await h.call('setupState'); render()
    }))
    const stepRow = (done, title, detail) => el('li', { class: done ? 'done' : '' }, el('span', { class: 'flow-check' }, ic(done ? 'check-circle' : 'circle')), el('div', {}, el('b', {}, title), detail ? el('div', { class: 'muted small' }, detail) : null))

    if (flow.choice === 'ClaudeLocal') {
      const st = state.localClaude
      return [
        el('h2', {}, 'Use Claude on this computer'),
        el('ul', { class: 'flow-todo' },
          stepRow(st.installed, 'Install Claude Code', st.installed ? `Installed${st.version ? ` (${st.version})` : ''}.` : el('button', { type: 'button', class: 'link-btn', onclick: h.guard(() => h.call('openUrl', 'https://claude.com/claude-code')) }, ic('download-simple'), 'Get Claude Code')),
          stepRow(st.signedIn, 'Sign in with your Claude account', st.signedIn ? 'Signed in.' : 'Open Claude Code and sign in when it asks — the same account you use for claude.ai.')),
        el('details', { class: 'flow-where' }, el('summary', {}, ic('question'), 'Where do I find this?'),
          el('p', {}, 'Claude Code is Anthropic’s app for using Claude on your computer. It comes with Claude Pro and Max plans. Install it, open it once, and sign in; Atrium finds it by itself and the apps use it — no key needed.')),
        el('div', { class: 'flow-foot' }, back, el('span', { class: 'spacer' }), recheck, next(st.installed && st.signedIn)),
      ]
    }

    if (flow.choice === 'Ollama') {
      const o = state.ollama || {}
      const models = o.models || []
      if (!flow.draft.ollamaModel) flow.draft.ollamaModel = models.find(m => /llama3\.2/.test(m)) || models[0] || 'llama3.2'
      return [
        el('h2', {}, 'Free AI on this computer'),
        el('ul', { class: 'flow-todo' },
          stepRow(!!o.running, 'Install and open Ollama', o.running ? 'Ollama is running.' : el('button', { type: 'button', class: 'link-btn', onclick: h.guard(() => h.call('openUrl', 'https://ollama.com/download')) }, ic('download-simple'), 'Get Ollama (free)')),
          stepRow(models.length > 0, 'Download a model', models.length
            ? el('label', { class: 'field' }, 'Model to use', el('select', { onchange: e => { flow.draft.ollamaModel = e.target.value } }, ...models.map(m => el('option', { value: m, selected: m === flow.draft.ollamaModel }, m))))
            : el('div', {}, 'In a terminal, run this (about 2 GB):', el('div', { class: 'flow-cmd' }, el('code', {}, 'ollama pull llama3.2'),
              btn('copy', '', 'neutral', h.guard(async () => { await navigator.clipboard.writeText('ollama pull llama3.2'); h.toast('Copied.') }), { title: 'Copy' }))))),
        el('details', { class: 'flow-where' }, el('summary', {}, ic('question'), 'Where do I find this?'),
          el('p', {}, 'Ollama is a free app from ollama.com that runs AI models on your own computer. After installing, a model is downloaded with one command. For apps that read photos (Plant Doctor, Wardrobe, Expense snaps), also run “ollama pull llama3.2-vision”.')),
        el('div', { class: 'flow-foot' }, back, el('span', { class: 'spacer' }), recheck, next(!!o.running && models.length > 0)),
      ]
    }

    // Key
    const p = PROVIDERS[flow.provider]
    const filled = () => p.fields.every(([k]) => (flow.draft[k] || '').trim())
    // Typing doesn't redraw the step (the box keeps focus), so update the button directly.
    const onType = key => e => { flow.draft[key] = e.target.value; const b = document.getElementById('flowNext'); if (b) b.disabled = !filled() }
    return [
      el('h2', {}, 'Connect an AI service'),
      el('div', { class: 'seg flow-seg' }, ...Object.entries(PROVIDERS).map(([id, pr]) =>
        el('button', { type: 'button', class: flow.provider === id ? 'on' : '', onclick: () => { flow.provider = id; render() } }, pr.label))),
      ...p.fields.map(([key, label, ph, secret]) => el('label', { class: 'field' }, label,
        el('input', { type: secret ? 'password' : 'text', value: flow.draft[key] || '', placeholder: ph, autocomplete: 'off', oninput: onType(key) }))),
      el('details', { class: 'flow-where', open: true }, el('summary', {}, ic('question'), 'Where do I find this?'),
        el('ol', {}, ...p.where.map(w => el('li', {}, w))),
        el('button', { type: 'button', class: 'link-btn', onclick: h.guard(() => h.call('openUrl', p.link[1])) }, ic('arrow-square-out'), p.link[0])),
      el('p', { class: 'muted small' }, ic('lock-simple'), ' Your key is kept on this computer only and handed to the apps when they start.'),
      el('div', { class: 'flow-foot' }, back, el('span', { class: 'spacer' }), next(filled())),
    ]
  }

  /** The settings this choice amounts to. */
  function aiSettings() {
    if (flow.choice === 'ClaudeLocal') return { preferred: 'ClaudeLocal' }
    if (flow.choice === 'Ollama') return { preferred: 'Ollama', ollamaEnabled: true, ollamaModel: flow.draft.ollamaModel }
    const ai = { preferred: flow.provider }
    for (const [k] of PROVIDERS[flow.provider].fields) ai[k] = (flow.draft[k] || '').trim()
    return ai
  }

  async function runTest() {
    flow.testing = true; render()
    try {
      flow.test = await h.call('aiTest', aiSettings())
      if (flow.test.ok) await h.call('saveSettings', { ai: aiSettings() })
    } catch (e) {
      flow.test = { ok: false, text: e.message }
    } finally { flow.testing = false; render() }
  }

  function step3() {
    const { el, ic, btn } = h
    const t = flow.test
    const back = btn('arrow-left', 'Back', 'neutral', () => { flow.step = 2; render() })
    if (flow.testing || !t) {
      return [el('div', { class: 'flow-testing' }, ic('circle-notch', 'bold', 'spin'), el('div', {}, el('b', {}, 'Asking the AI to say “ready”…'), el('div', { class: 'muted small' }, 'This takes a few seconds.')))]
    }
    if (t.ok) {
      return [
        el('div', { class: 'flow-result ok' }, ic('check-circle', 'fill'), el('div', {}, el('b', {}, 'It works.'), el('div', {}, `The AI replied: “${t.reply}”. Your apps will use it from now on.`))),
        el('div', { class: 'flow-foot' }, back, el('span', { class: 'spacer' }), btn('arrow-right', 'Open your first app', 'primary', () => { flow.step = 4; render() })),
      ]
    }
    return [
      el('div', { class: 'flow-result bad' }, ic('warning-circle', 'fill'), el('div', {}, el('b', {}, 'Not yet.'), el('div', {}, t.text),
        t.next?.url ? el('button', { type: 'button', class: 'link-btn', onclick: h.guard(() => h.call('openUrl', t.next.url)) }, ic('arrow-square-out'), t.next.label) : null)),
      el('div', { class: 'flow-foot' }, back, el('span', { class: 'spacer' }), btn('arrow-clockwise', 'Test again', 'primary', h.guard(runTest))),
    ]
  }

  function step4() {
    const { el, ic, btn } = h
    const apps = h.getApps()
    const picks = FIRST_APPS.filter(f => apps.some(a => a.slug === f.slug))
    return [
      el('h2', {}, 'Try something useful right now'),
      el('div', { class: 'flow-apps' }, ...picks.map(f => {
        const a = apps.find(x => x.slug === f.slug)
        return el('div', { class: 'flow-app' },
          el('span', { class: 'flow-choice-icon', style: { '--c1': a.palette?.[0] || '#158a92' } }, ic(f.icon, 'fill')),
          el('div', {}, el('b', {}, f.task), el('div', { class: 'muted small' }, `${a.title} — ${f.how}`)),
          btn('arrow-up-right', 'Open', 'primary', h.guard(async () => { await h.call('setupDone', true); close(); h.launch(a) })))
      })),
      el('div', { class: 'flow-foot' },
        el('span', { class: 'muted small' }, 'Everything else is in Apps. You can change your AI any time in Settings, or run this again from “Setup & help”.'),
        btn('squares-four', 'See all apps', 'neutral', h.guard(async () => { await h.call('setupDone', true); close(); h.showApps() }))),
    ]
  }

  return { mount, open, close }
})()
