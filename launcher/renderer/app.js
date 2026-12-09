// Atrium (App Launcher) UI — the same file runs in the desktop window (window.launcher
// from preload.js) and on a phone browser (fetch + EventSource to remote.js).
// Icons are Phosphor (vendor/phosphor): <i class="ph ph-name">, ph-bold, ph-fill.
(() => {
  'use strict'

  // ── Transport ────────────────────────────────────────────────────────────
  const desktop = !!(window.launcher && window.launcher.desktop)
  const call = desktop
    ? (method, ...args) => window.launcher.call(method, ...args)
    : async (method, ...args) => {
        const res = await fetch('/rpc', {
          method: 'POST', credentials: 'same-origin',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ method, args }),
        })
        if (res.status === 401) { location.reload(); throw new Error('Not paired') }
        const data = await res.json().catch(() => ({}))
        if (!res.ok || data.error) throw new Error(data.error || `Request failed (${res.status})`)
        return data.result
      }
  const onEvent = desktop
    ? fn => window.launcher.onEvent(fn)
    : fn => {
        let es
        const open = () => {
          es = new EventSource('/events', { withCredentials: true })
          es.onmessage = e => { try { fn(JSON.parse(e.data)) } catch { /* ignore */ } }
          es.onerror = () => { es.close(); setTimeout(open, 2000) }
        }
        open()
      }
  document.body.classList.toggle('is-phone', !desktop)

  // ── Helpers ──────────────────────────────────────────────────────────────
  const $ = sel => document.querySelector(sel)
  const el = (tag, props = {}, ...kids) => {
    const n = document.createElement(tag)
    for (const [k, v] of Object.entries(props)) {
      if (k === 'class') n.className = v
      // setProperty, because Object.assign ignores custom properties like --c1.
      else if (k === 'style') for (const [sk, sv] of Object.entries(v)) n.style.setProperty(sk.startsWith('--') ? sk : sk.replace(/[A-Z]/g, c => `-${c.toLowerCase()}`), sv)
      else if (k.startsWith('on')) n.addEventListener(k.slice(2), v)
      else if (v !== false && v != null) n.setAttribute(k, v === true ? '' : v)
    }
    for (const kid of kids.flat()) if (kid != null && kid !== false) n.append(kid.nodeType ? kid : String(kid))
    return n
  }
  /** A Phosphor icon. weight: 'regular' | 'bold' | 'fill'. */
  const ic = (name, weight = 'regular', extra = '') =>
    el('i', { class: `${weight === 'regular' ? 'ph' : `ph-${weight}`} ph-${name}${extra ? ` ${extra}` : ''}`, 'aria-hidden': 'true' })
  /** A button with an icon. With no text it's a square icon button and `title` is its label. */
  const btn = (icon, text, cls, onclick, extra = {}) =>
    el('button', { class: `btn ${cls}${text ? '' : ' icon'}`, type: 'button', onclick, 'aria-label': text ? null : extra.title, ...extra },
      typeof icon === 'string' ? ic(icon) : icon, text || null)

  let toastTimer
  const toast = (msg, err = false) => {
    const t = $('#toast')
    t.replaceChildren(ic(err ? 'warning-circle' : 'check-circle', 'fill'), el('span', {}, msg))
    t.className = `toast show${err ? ' err' : ''}`
    clearTimeout(toastTimer)
    toastTimer = setTimeout(() => { t.className = 'toast' }, 3800)
  }
  const guard = fn => async (...a) => { try { return await fn(...a) } catch (e) { toast(e.message, true) } }

  // Dropdowns: the native arrow is tiny and inconsistent, so each <select> gets
  // a wrapper with a Phosphor caret instead.
  document.querySelectorAll('select').forEach(sel => {
    const wrap = el('span', { class: `select${sel.closest('.claude-controls') ? ' compact' : ''}` })
    sel.replaceWith(wrap)
    wrap.append(sel, ic('caret-down'))
  })

  // ── Tabs ─────────────────────────────────────────────────────────────────
  let tabState = { active: null, tabs: [] } // apps open inside the launcher (see renderAppTabs)
  let currentTab = 'apps'
  const PAGES = {
    apps: ['Apps', 'Open any app — if it isn’t ready yet, it gets ready by itself.'],
    claude: ['Claude', 'Ask how anything works, or have Claude change an app for you.'],
    settings: ['Settings', 'The AI service the apps use, this computer, and phone access.'],
  }
  function showTab(name) {
    currentTab = name
    if (tabState.active) call('tab', null)
    document.querySelectorAll('.nav-item[data-tab]').forEach(b => b.classList.toggle('active', b.dataset.tab === name && !tabState.active))
    document.querySelectorAll('.panel').forEach(p => p.classList.toggle('active', p.id === `tab-${name}`))
    setHeader()
    if (name === 'settings') loadSettings()
    if (name === 'claude') loadClaudeStatus()
  }
  document.querySelectorAll('.nav-item[data-tab]').forEach(b => b.addEventListener('click', () => showTab(b.dataset.tab)))
  if (!desktop) $('#subtitle').textContent = 'Connected from your phone'

  // Sidebar: each section folds away from its heading, and the whole sidebar
  // shrinks to an icon rail (button or Ctrl+B). Both are remembered.
  const remember = (key, value) => { try { localStorage.setItem(key, JSON.stringify(value)) } catch { /* private mode */ } }
  const recall = (key, fallback) => { try { return JSON.parse(localStorage.getItem(key)) ?? fallback } catch { return fallback } }
  const folded = new Set(recall('launcher.foldedSections', []))
  document.querySelectorAll('.side-group[data-section]').forEach(group => {
    const head = group.querySelector('.side-label')
    const apply = () => {
      const isFolded = folded.has(group.dataset.section)
      group.classList.toggle('folded', isFolded)
      head.setAttribute('aria-expanded', String(!isFolded))
      head.title = isFolded ? 'Show this section' : 'Hide this section'
    }
    head.addEventListener('click', () => {
      folded.has(group.dataset.section) ? folded.delete(group.dataset.section) : folded.add(group.dataset.section)
      remember('launcher.foldedSections', [...folded])
      apply()
    })
    apply()
  })
  function setRail(on) {
    document.body.classList.toggle('rail', on)
    const t = $('#railToggle')
    t.setAttribute('aria-pressed', String(on))
    t.title = on ? 'Expand sidebar (Ctrl+B)' : 'Collapse sidebar (Ctrl+B)'
    t.setAttribute('aria-label', on ? 'Expand sidebar' : 'Collapse sidebar')
    remember('launcher.rail', on)
  }
  if (desktop) {
    setRail(!!recall('launcher.rail', false))
    $('#railToggle').addEventListener('click', () => setRail(!document.body.classList.contains('rail')))
    document.addEventListener('keydown', e => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'b') { e.preventDefault(); setRail(!document.body.classList.contains('rail')) }
    })
  } else $('#railToggle').classList.add('hidden')

  /** The page header: the page (or open app) name, a line about it, its actions. */
  function setHeader() {
    const a = tabState.active ? apps.find(x => x.slug === tabState.active) : null
    const [title, caption] = a ? [a.title, a.blurb || ''] : PAGES[currentTab]
    $('#pageTitle').textContent = title
    $('#pageCaption').textContent = caption
    $('#appTools').classList.toggle('hidden', !a)
    $('#stopAll').classList.toggle('hidden', !!a || currentTab !== 'apps' || !apps.some(isLive))
    document.querySelectorAll('.nav-item[data-tab]').forEach(b => b.classList.toggle('active', !a && b.dataset.tab === currentTab))
  }

  // Keyboard: Ctrl+1/2/3 switch tabs, Ctrl+K (or /) searches apps.
  document.addEventListener('keydown', e => {
    const mod = e.ctrlKey || e.metaKey
    if (mod && ['1', '2', '3'].includes(e.key)) { e.preventDefault(); showTab(['apps', 'claude', 'settings'][Number(e.key) - 1]) }
    const typing = /^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement?.tagName)
    if ((mod && e.key.toLowerCase() === 'k') || (e.key === '/' && !typing)) {
      e.preventDefault(); showTab('apps'); $('#search').focus(); $('#search').select()
    }
  })

  // ── Apps ─────────────────────────────────────────────────────────────────
  // Written for people who aren't developers: one "Open" button does
  // everything (start if needed, then the app's window opens by itself), the
  // state is one plain word, and the technical bits (restart, details) live in
  // the ⋯ menu.
  let apps = []
  let filter = 'all'
  let alwaysOn = false // "get every app ready" on: Close restarts apps
  const busy = new Set()

  const isLive = a => a.backend !== 'stopped' || a.frontend !== 'stopped'
  const isReady = a => a.backend === 'running' && a.frontend === 'running'
  /** One state for the whole app: idle | starting | ready | problem — plus progress for "starting". */
  function status(a) {
    if (a.problem) return { kind: 'problem' }
    if (isReady(a)) return { kind: 'ready' }
    if (!isLive(a)) return { kind: 'idle' }
    const parts = [a.backend, a.frontend]
    if (parts.includes('installing')) return { kind: 'starting', step: 1, text: a.opening ? 'Setting up for the first time — it opens by itself when done…' : 'Setting up for the first time…' }
    if (parts.includes('running')) return { kind: 'starting', step: 3, text: 'Almost ready…' }
    return { kind: 'starting', step: 2, text: a.opening ? 'Getting it ready — it opens by itself…' : 'Getting it ready…' }
  }

  async function launch(a) {
    busy.add(a.slug); renderApps()
    try { await call('launch', a.slug) } finally { busy.delete(a.slug); refresh() }
  }
  async function act(a, method, msg) {
    busy.add(a.slug); renderApps()
    try { await call(method, a.slug); if (msg) toast(msg) } finally { busy.delete(a.slug); refresh() }
  }

  // The ⋯ menu: one shared popover, placed under whichever button opened it.
  const menu = el('div', { class: 'menu hidden', role: 'menu' })
  document.body.append(menu)
  const closeMenu = () => { menu.classList.add('hidden'); menu.replaceChildren() }
  document.addEventListener('click', e => { if (!menu.contains(e.target) && !e.target.closest('.more')) closeMenu() })
  document.addEventListener('keydown', e => { if (e.key === 'Escape') closeMenu() })
  window.addEventListener('resize', closeMenu)
  document.addEventListener('scroll', closeMenu, true)
  function openMenu(anchor, items) {
    if (!menu.classList.contains('hidden') && menu.dataset.for === anchor.dataset.slug) { closeMenu(); return }
    menu.dataset.for = anchor.dataset.slug
    menu.replaceChildren(...items.filter(Boolean).map(it => it === '-' ? el('hr')
      : el('button', { type: 'button', role: 'menuitem', class: it.danger ? 'danger' : '', onclick: () => { closeMenu(); it.run() } }, ic(it.icon), it.label)))
    menu.classList.remove('hidden')
    const r = anchor.getBoundingClientRect()
    const w = menu.offsetWidth, h = menu.offsetHeight
    menu.style.left = `${Math.max(8, Math.min(r.right - w, innerWidth - w - 8))}px`
    menu.style.top = `${r.bottom + 6 + h > innerHeight ? r.top - h - 6 : r.bottom + 6}px`
  }

  function appCard(a) {
    const st = status(a)
    const c1 = a.palette?.[0] || '#158a92', c2 = a.palette?.[2] || '#126f78'
    const working = busy.has(a.slug)
    const missing = !a.exists || !a.ready

    // The one button.
    let primary
    if (missing) {
      primary = el('span', { class: 'missing' }, ic('warning-circle'), 'This app isn’t on this computer')
    } else if (!desktop) {
      // From the phone you can get an app going; it opens on the computer.
      primary = st.kind === 'idle' || st.kind === 'problem'
        ? btn(working ? ic('circle-notch', 'bold', 'spin') : ic('play', 'fill'), st.kind === 'problem' ? 'Try again' : 'Start', 'go', guard(() => launch(a)), { disabled: working })
        : null
    } else if (st.kind === 'starting' && a.opening) {
      primary = btn(ic('circle-notch', 'bold', 'spin'), 'Opening…', 'go', null, { disabled: true })
    } else if (st.kind === 'starting') {
      // Warming up in the background: Open now means "open it as soon as it's ready".
      primary = btn(working ? ic('circle-notch', 'bold', 'spin') : 'arrow-up-right', 'Open', 'go', guard(() => launch(a)), { disabled: working })
    } else {
      primary = btn(working ? ic('circle-notch', 'bold', 'spin') : st.kind === 'problem' ? 'arrow-clockwise' : 'arrow-up-right',
        st.kind === 'problem' ? 'Try again' : 'Open', st.kind === 'ready' ? 'open' : 'go', guard(() => launch(a)), { disabled: working })
    }

    // What's going on, in one line.
    let line = null
    if (st.kind === 'ready') line = el('div', { class: 'status ready' }, el('span', { class: 'live-dot' }), desktop ? 'Ready' : 'Ready — open it on the computer')
    if (st.kind === 'starting') {
      line = el('div', { class: 'status starting' },
        el('div', { class: 'progress', role: 'progressbar', 'aria-valuemin': 0, 'aria-valuemax': 4, 'aria-valuenow': st.step },
          el('span', { style: { width: `${st.step * 25}%` } })),
        el('span', {}, st.text))
    }
    if (st.kind === 'problem') {
      line = el('div', { class: 'status problem' },
        ic('warning-circle', 'fill'),
        el('div', {},
          el('b', {}, 'Couldn’t start. '), a.problem.text,
          a.problem.fix && desktop ? el('div', {}, el('button', { type: 'button', class: 'link-btn', onclick: guard(() => call('openUrl', a.problem.fix.url)) }, ic('download-simple'), a.problem.fix.label)) : null))
    }

    const more = el('button', { class: 'mini more', type: 'button', title: 'More', 'aria-label': `More for ${a.title}`, 'aria-haspopup': 'menu', 'data-slug': a.slug })
    more.append(ic('dots-three-outline', 'fill'))
    more.addEventListener('click', e => {
      e.stopPropagation()
      openMenu(more, [
        desktop && st.kind === 'ready' ? { icon: 'browser', label: 'Open in my web browser', run: guard(() => call('open', a.slug, 'browser')) } : null,
        desktop && st.kind === 'ready' ? { icon: 'arrow-square-out', label: 'Open in its own window', run: guard(() => call('open', a.slug, 'window')) } : null,
        // Restart is always offered: for a running app, one with a problem, or one that's off.
        desktop && !missing ? { icon: 'arrow-clockwise', label: 'Restart', run: guard(() => act(a, 'restart', `Restarting ${a.title}…`)) } : null,
        // With apps kept ready, Restart already says it all; otherwise offer Close.
        (isLive(a) || a.problem) && !alwaysOn ? { icon: 'power', label: 'Close app', danger: true, run: guard(() => act(a, 'stop', `${a.title} closed.`)) } : null,
        isLive(a) || a.problem ? '-' : null,
        { icon: 'push-pin', label: a.pinned ? 'Unpin' : 'Pin to the top', run: guard(async () => { await call('pin', a.slug, !a.pinned); a.pinned = !a.pinned; renderApps() }) },
        { icon: 'sparkle', label: 'Ask Claude about this app', run: () => askClaudeAbout(a) },
        { icon: 'lifebuoy', label: 'Troubleshooting details', run: () => showLogs(a) },
      ])
    })

    return el('article', { class: `app ${st.kind}`, style: { '--c1': c1, '--c2': c2 } },
      el('div', { class: 'app-head' },
        el('div', { class: 'app-icon' }, ic(a.icon || 'squares-four', 'fill')),
        el('div', { class: 'app-title' }, el('h3', {}, a.title), a.pinned ? el('span', { class: 'pinned-tag', title: 'Pinned' }, ic('push-pin', 'fill')) : null),
        more,
      ),
      el('p', { class: 'blurb' }, a.blurb || ''),
      line,
      primary || st.kind === 'ready' ? el('div', { class: 'actions' }, primary,
        desktop && st.kind === 'ready'
          ? (alwaysOn
            ? btn('arrow-clockwise', '', 'ghost', guard(() => act(a, 'stop', `${a.title} is starting fresh…`)), { title: 'Close and start fresh' })
            : btn('power', '', 'ghost', guard(() => act(a, 'stop', `${a.title} closed.`)), { title: 'Close app' }))
          : null) : null,
    )
  }

  function renderApps() {
    const q = $('#search').value.trim().toLowerCase()
    const counts = { all: apps.length, running: apps.filter(isReady).length, pinned: apps.filter(a => a.pinned).length }
    $('#countAll').textContent = counts.all
    $('#countRunning').textContent = counts.running
    $('#countPinned').textContent = counts.pinned
    document.querySelectorAll('#filters .chip').forEach(c => c.classList.toggle('active', c.dataset.filter === filter))
    document.querySelector('#filters [data-filter="running"]').classList.toggle('live', counts.running > 0)
    setHeader()
    // Sidebar footer: how many apps are ready right now.
    const ready = apps.filter(isReady).length
    $('#footCount').textContent = String(ready)
    $('#footTitle').textContent = apps.length ? `${ready} of ${apps.length} apps ready` : 'No apps found'
    $('#footOk').classList.toggle('hidden', !apps.length || ready < apps.length)

    const shown = apps
      .filter(a => filter === 'all' || (filter === 'running' ? isReady(a) : a.pinned))
      .filter(a => !q || `${a.title} ${a.blurb} ${a.slug}`.toLowerCase().includes(q))
      // Pinned first, then running, then the usual order.
      .sort((x, y) => (y.pinned - x.pinned) || (isLive(y) - isLive(x)) || (x.fePort - y.fePort))
    $('#grid').replaceChildren(...shown.map(appCard))

    const empty = $('#gridEmpty')
    empty.classList.toggle('hidden', shown.length > 0 || apps.length === 0)
    if (!shown.length) {
      const [icon, text] = q ? ['magnifying-glass', `No app matches “${q}”.`]
        : filter === 'running' ? ['moon-stars', 'No apps are ready yet.']
        : ['push-pin', 'Nothing pinned yet. Use ⋯ → Pin to the top on the apps you use most.']
      empty.replaceChildren(ic(icon, 'regular'), el('p', {}, text))
    }
    fillClaudeFolders()
  }

  let refreshing = false
  async function refresh() {
    if (refreshing) return
    refreshing = true
    try {
      const [list, warm] = await Promise.all([call('apps'), desktop ? call('warmup').catch(() => null) : null])
      apps = list
      renderApps()
      renderWarmUp(warm)
      // Apps kept ready: "Close" restarts instead of switching off.
      if (warm && alwaysOn !== !!warm.alwaysOn) { alwaysOn = !!warm.alwaysOn; renderApps() }
      $('#stopAll').replaceChildren(ic(alwaysOn ? 'arrow-clockwise' : 'power'), alwaysOn ? 'Restart all' : 'Close all')
      renderAppTabs()
    } catch (e) { toast(e.message, true) } finally { refreshing = false }
  }

  // ── Apps open inside the launcher ────────────────────────────────────────
  // Opening an app shows it here, under a slim bar: "All apps" to go back, and
  // a tab per opened app. While an app is still getting ready its tab shows a
  // plain "getting it ready" screen; the app replaces it by itself.
  function renderAppTabs() {
    const on = desktop && !!tabState.active
    document.body.classList.toggle('app-mode', on)
    $('#stage').classList.toggle('hidden', !on)
    // Sidebar: every app open inside the launcher, under "Open apps".
    $('#openGroup').classList.toggle('hidden', !desktop || !tabState.tabs.length)
    $('#openCount').textContent = tabState.tabs.length ? String(tabState.tabs.length) : ''
    $('#appTabs').replaceChildren(...tabState.tabs.map(t => {
      const a = apps.find(x => x.slug === t.slug)
      const caption = a?.problem ? 'Couldn’t start' : t.loading ? 'Getting ready…' : 'Open'
      return el('div', { class: `nav-item app-item${t.slug === tabState.active ? ' active' : ''}`, style: { '--c1': t.palette?.[0] || '#158a92' } },
        el('button', { type: 'button', role: 'tab', class: 'nav-main', 'aria-selected': String(t.slug === tabState.active), onclick: guard(() => call('tab', t.slug)) },
          el('span', { class: 'app-dot' }, t.loading && !a?.problem ? ic('circle-notch', 'bold', 'spin') : ic(t.icon || 'squares-four', 'fill')),
          el('span', { class: 'nav-text' }, el('span', { class: 'nav-name' }, t.title), el('span', { class: 'nav-caption' }, caption))),
        el('button', { type: 'button', class: 'nav-close', title: `Close ${t.title}’s tab`, 'aria-label': `Close ${t.title}’s tab`, onclick: guard(() => call('closeTab', t.slug)) }, ic('x')))
    }))
    setHeader()
    if (!on) return
    const active = tabState.tabs.find(t => t.slug === tabState.active)
    const a = apps.find(x => x.slug === tabState.active)
    $('#appTools').replaceChildren(
      active && !active.loading ? btn('arrow-clockwise', '', 'neutral', guard(() => call('reloadTab', active.slug)), { title: 'Reload this page' }) : null,
      a ? btn('browser', '', 'neutral', guard(() => call('open', a.slug, 'browser')), { title: 'Open in my web browser', disabled: !isReady(a) }) : null,
      a ? btn('arrow-square-out', '', 'neutral', guard(async () => { await call('open', a.slug, 'window') }), { title: 'Open in its own window', disabled: !isReady(a) }) : null,
      a ? btn('x', 'Close tab', 'neutral', guard(() => call('closeTab', a.slug))) : null)
    // Behind the app: what you see until it's ready (or if it can't start).
    const stage = $('#stage')
    if (!a || !active?.loading) { stage.replaceChildren(); return }
    const st = status(a)
    stage.replaceChildren(el('div', { class: 'stage-wait', style: { '--c1': a.palette?.[0] || '#158a92', '--c2': a.palette?.[2] || '#126f78' } },
      el('div', { class: 'stage-icon' }, ic(a.icon || 'squares-four', 'fill')),
      el('h2', {}, a.title),
      st.kind === 'problem'
        ? el('div', { class: 'status problem' }, ic('warning-circle', 'fill'), el('div', {}, el('b', {}, 'Couldn’t start. '), a.problem.text,
            el('div', { class: 'stage-actions' },
              a.problem.fix ? el('button', { type: 'button', class: 'link-btn', onclick: guard(() => call('openUrl', a.problem.fix.url)) }, ic('download-simple'), a.problem.fix.label) : null,
              btn('arrow-clockwise', 'Try again', 'go', guard(() => launch(a))))))
        : el('div', { class: 'status starting' },
            el('div', { class: 'progress' }, el('span', { style: { width: `${(st.step || 1) * 25}%` } })),
            el('span', {}, st.kind === 'starting' ? st.text.replace(' — it opens by itself…', '…') : 'Getting it ready…'))))
  }
  // Tell the main process where the app goes; it keeps the app lined up with #stage.
  function reportStage() {
    if (!desktop) return
    if (!tabState.active) return
    const r = $('#stage').getBoundingClientRect()
    call('stage', { x: r.left, y: r.top, width: r.width, height: r.height }).catch(() => {})
  }
  if (desktop) {
    new ResizeObserver(reportStage).observe($('#stage'))
  }

  // Warm-up: every app is got ready in the background when the launcher opens.
  // While that's going on, one quiet line says how far along it is.
  function renderWarmUp(w) {
    const box = $('#warm')
    if (!w || !w.active) { box.replaceChildren(); box.classList.add('hidden'); return }
    box.classList.remove('hidden')
    box.replaceChildren(
      ic('lightning', 'fill'),
      el('div', { class: 'warm-text' },
        el('b', {}, `Getting your apps ready in the background — ${w.ready} of ${w.total} ready`),
        el('div', { class: 'progress', role: 'progressbar', 'aria-valuemin': 0, 'aria-valuemax': w.total, 'aria-valuenow': w.ready },
          el('span', { style: { width: `${Math.round((w.ready / Math.max(1, w.total)) * 100)}%` } })),
        el('span', { class: 'small muted' }, w.lowMemory
          ? 'This computer is short on memory, so the rest are being set up to open quickly rather than kept running.'
          : 'You can open any app now — the ones not ready yet open as soon as they are.')),
      btn('pause', 'Not now', 'ghost', guard(async () => { await call('warmupStop'); toast('Stopped getting apps ready. Apps still open when you press Open.'); refresh() })))
  }
  $('#search').addEventListener('input', renderApps)
  $('#search').addEventListener('keydown', e => {
    // Enter on a single match opens it.
    if (e.key !== 'Enter') return
    const cards = [...document.querySelectorAll('#grid .app')]
    if (cards.length === 1) cards[0].querySelector('.actions .btn')?.click()
  })
  document.querySelectorAll('#filters .chip').forEach(c => c.addEventListener('click', () => { filter = c.dataset.filter; renderApps() }))
  $('#stopAll').addEventListener('click', guard(async () => { await call('stopAll'); toast(alwaysOn ? 'Restarting every app…' : 'Closing all apps…'); refresh() }))

  // Banners: what's missing before anything can work, said once, at the top.
  async function checkSetup() {
    const box = $('#setup')
    const banners = []
    if (desktop) {
      const req = await call('requirements').catch(() => ({ ok: true, missing: [] }))
      if (!req.ok) {
        banners.push(el('div', { class: 'banner warn' },
          ic('wrench', 'fill'),
          el('div', { class: 'banner-text' },
            el('b', {}, 'One-time setup: this computer needs a couple of free programs to run the apps.'),
            el('div', { class: 'banner-links' }, ...req.missing.map(m =>
              el('button', { type: 'button', class: 'link-btn', onclick: guard(() => call('openUrl', m.url)) }, ic('download-simple'), `Get ${m.name}`))),
            el('span', { class: 'small muted' }, 'Install them, then press Check again.')),
          btn('arrow-clockwise', 'Check again', 'ghost', guard(async () => {
            const r = await call('requirements', true)
            await checkSetup()
            if (r.ok) { await call('warmupStart'); refresh() }
          }))))
      }
      const s = await call('settings').catch(() => null)
      if (s && !s.ai.hasAnthropicKey && !s.ai.hasAzureKey && !s.ai.hasOpenaiKey && !s.ai.ollamaEnabled && !s.ai.localClaude?.ready) {
        banners.push(el('div', { class: 'banner info' },
          ic('sparkle', 'fill'),
          el('div', { class: 'banner-text' },
            el('b', {}, 'The apps need an AI service to read photos and write for you.'),
            el('span', { class: 'small muted' }, 'Sign in to Claude Code on this computer and the apps use it with no key — or add a Claude, Azure or OpenAI key, or turn on Ollama.')),
          btn('arrow-right', 'Set up AI', 'hot', () => showTab('settings'))))
      }
    }
    box.replaceChildren(...banners)
  }

  // Troubleshooting details (the apps' raw output), for sending to whoever helps.
  let logApp = null, logPart = 'be', logTimer = null
  async function paintLogs() {
    if (!logApp) return
    const logs = await call('logs', logApp.slug).catch(() => ({ be: [], fe: [] }))
    const body = $('#logsBody')
    const atBottom = body.scrollTop + body.clientHeight >= body.scrollHeight - 30
    body.textContent = (logs[logPart] || []).join('\n') || 'Nothing here yet — open the app first.'
    if (atBottom) body.scrollTop = body.scrollHeight
  }
  function showLogs(a) {
    logApp = a
    $('#logsTitle').replaceChildren(el('span', { class: 'logs-icon', style: { '--c1': a.palette?.[0] || '#158a92', '--c2': a.palette?.[2] || '#126f78' } }, ic(a.icon, 'fill')), `${a.title} — troubleshooting details`)
    if (!$('#logs').open) $('#logs').showModal()
    paintLogs()
    clearInterval(logTimer)
    logTimer = setInterval(paintLogs, 1500)
  }
  $('#logs').addEventListener('close', () => { clearInterval(logTimer); logApp = null })
  document.querySelectorAll('.logs-tabs .tab').forEach(b => b.addEventListener('click', () => {
    logPart = b.dataset.log
    document.querySelectorAll('.logs-tabs .tab').forEach(x => x.classList.toggle('active', x === b))
    paintLogs()
  }))
  $('#logsCopy').addEventListener('click', guard(async () => {
    // Both parts, so one paste tells the whole story.
    const logs = await call('logs', logApp.slug)
    await navigator.clipboard.writeText(`${logApp.title}\n\n== Service ==\n${logs.be.join('\n')}\n\n== Screens ==\n${logs.fe.join('\n')}`)
    toast('Details copied — paste them into a message to whoever helps you.')
  }))

  // ── Claude ───────────────────────────────────────────────────────────────
  let convo = null, current = null, claudeReady = false, phoneAllowEdits = false

  async function loadClaudeStatus() {
    const st = await call('claudeStatus').catch(e => ({ available: false, error: e.message }))
    claudeReady = st.available
    phoneAllowEdits = !!st.phoneAllowEdits
    const box = $('#claudeStatus')
    box.className = `claude-status ${st.available ? 'ok' : 'bad'}`
    box.replaceChildren(
      ic(st.available ? 'check-circle' : 'warning-circle', 'fill'),
      el('span', {}, st.available
        ? 'Claude is ready'
        : 'Claude isn’t installed on this computer yet. Install Claude Code, then come back to this tab.'))
    const editOpt = $('#claudeMode').querySelector('option[value="acceptEdits"]')
    editOpt.disabled = !desktop && !phoneAllowEdits
    if (editOpt.disabled) { $('#claudeMode').value = 'plan'; editOpt.textContent = 'Make changes (allow on the computer first)' }
    else editOpt.textContent = 'Make changes to the app'
    $('#send').disabled = !claudeReady
    if (!convo && claudeReady) convo = await call('claudeNew')
  }

  function fillClaudeFolders() {
    const sel = $('#claudeApp')
    const keep = sel.value
    const opts = [el('option', { value: '__repo__' }, 'All the apps')]
      .concat(apps.filter(a => a.exists).sort((x, y) => x.title.localeCompare(y.title)).map(a => el('option', { value: a.slug }, a.title)))
    if (sel.options.length !== opts.length) {
      sel.replaceChildren(...opts)
      sel.value = keep && [...sel.options].some(o => o.value === keep) ? keep : '__repo__'
    }
  }

  function chatEmpty() {
    const about = $('#claudeApp').value === '__repo__' || !$('#claudeApp').value ? 'any of the apps' : $('#claudeApp').selectedOptions[0].textContent
    $('#chat').replaceChildren(el('div', { class: 'chat-empty' },
      ic('sparkle', 'fill'),
      el('h3', {}, `Ask Claude about ${about}`),
      el('p', {}, 'How to use it, why something isn’t working, or a change you’d like. Claude only explains unless you let it make changes.'),
    ))
  }

  function askClaudeAbout(a) {
    showTab('claude')
    $('#claudeApp').value = a.slug
    newChat()
    $('#prompt').focus()
  }

  // Minimal, safe rendering: fenced code blocks and inline `code`; everything else is text.
  function renderText(target, text) {
    target.replaceChildren()
    const parts = text.split(/```(?:[\w-]*)\n?([\s\S]*?)(?:```|$)/)
    parts.forEach((part, i) => {
      if (i % 2 === 1) { target.append(el('pre', {}, part)); return }
      part.split(/(`[^`\n]+`)/).forEach(seg => {
        if (/^`[^`]+`$/.test(seg)) target.append(el('code', {}, seg.slice(1, -1)))
        else if (seg) target.append(document.createTextNode(seg))
      })
    })
  }

  function addMsg(kind, text = '') {
    $('#chat .chat-empty')?.remove()
    const body = el('div', { class: 'body' })
    const avatar = kind === 'user' ? null : el('span', { class: 'avatar' }, ic(kind === 'err' ? 'warning-circle' : 'sparkle', 'fill'))
    const node = el('div', { class: `msg ${kind}` }, avatar, el('div', { class: 'bubble' }, body))
    if (text) renderText(body, text)
    $('#chat').append(node)
    $('#chat').scrollTop = $('#chat').scrollHeight
    return { node, body, text, tools: null }
  }
  const markError = m => {
    m.node.className = 'msg err'
    m.node.querySelector('.avatar')?.replaceChildren(ic('warning-circle', 'fill'))
  }

  function setRunning(on) {
    $('#send').classList.toggle('hidden', on)
    $('#stopClaude').classList.toggle('hidden', !on)
    $('#prompt').disabled = on
  }

  async function newChat() {
    if (convo) await call('claudeReset', convo).catch(() => {})
    convo = await call('claudeNew').catch(() => null)
    current = null
    chatEmpty()
    setRunning(false)
  }
  $('#claudeNew').addEventListener('click', guard(newChat))
  $('#claudeApp').addEventListener('change', guard(newChat))

  $('#composer').addEventListener('submit', guard(async e => {
    e.preventDefault()
    const message = $('#prompt').value.trim()
    if (!message || !claudeReady) return
    if (!convo) convo = await call('claudeNew')
    addMsg('user', message)
    $('#prompt').value = ''
    current = addMsg('claude')
    current.body.classList.add('typing')
    setRunning(true)
    try {
      const r = await call('claudeSend', convo, { message, app: $('#claudeApp').value, permissionMode: $('#claudeMode').value })
      if (r?.mode === 'plan' && $('#claudeMode').value !== 'plan') toast('From the phone Claude can only explain — allow changes on the computer first.')
    } catch (err) {
      markError(current)
      current.body.classList.remove('typing')
      renderText(current.body, err.message)
      current = null
      setRunning(false)
    }
  }))
  $('#prompt').addEventListener('keydown', e => {
    if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); $('#composer').requestSubmit() }
  })
  $('#stopClaude').addEventListener('click', guard(() => call('claudeStop', convo)))

  // Tool calls get an icon for what kind of thing Claude did.
  const toolIcon = name => {
    const n = String(name).toLowerCase()
    if (/read|view|cat/.test(n)) return 'file-text'
    if (/grep|search|glob|find/.test(n)) return 'magnifying-glass'
    if (/edit|write|replace/.test(n)) return 'pencil-simple'
    if (/bash|shell|powershell|exec/.test(n)) return 'terminal'
    if (/web|fetch/.test(n)) return 'globe'
    if (/todo|task|plan/.test(n)) return 'list-checks'
    return 'wrench'
  }

  function onClaude(id, ev) {
    if (id !== convo) return
    if (!current && (ev.type === 'text' || ev.type === 'tool')) { current = addMsg('claude'); setRunning(true) }
    if (ev.type === 'text') {
      current.text += ev.text
      renderText(current.body, current.text)
    } else if (ev.type === 'tool') {
      if (!current.tools) { current.tools = el('div', { class: 'tools' }); current.node.querySelector('.bubble').append(current.tools) }
      current.tools.append(el('div', { class: 'tool' }, ic(toolIcon(ev.name)), el('b', {}, ev.name), ev.input ? el('span', {}, ev.input) : null))
    } else if (ev.type === 'done' || ev.type === 'error') {
      if (!current) current = addMsg('claude')
      current.body.classList.remove('typing')
      if (ev.type === 'error') {
        markError(current)
        renderText(current.body, (current.text ? current.text + '\n\n' : '') + ev.message)
      } else {
        if (!current.text && ev.text) renderText(current.body, ev.text)
        if (ev.costUsd != null) current.node.querySelector('.bubble').append(el('div', { class: 'meta' }, ic('check'), `Done · $${Number(ev.costUsd).toFixed(4)}`))
      }
      current = null
      setRunning(false)
    }
    $('#chat').scrollTop = $('#chat').scrollHeight
  }

  // ── Settings ─────────────────────────────────────────────────────────────
  const keyFields = [['anthropicKey', 'hasAnthropicKey'], ['azureKey', 'hasAzureKey'], ['openaiKey', 'hasOpenaiKey']]

  async function loadSettings() {
    const s = await call('settings').catch(e => { toast(e.message, true); return null })
    if (!s) return
    $('#aiPreferred').value = s.ai.preferred
    for (const f of ['anthropicModel', 'azureEndpoint', 'azureDeployment', 'openaiModel', 'ollamaUrl', 'ollamaModel']) $(`#${f}`).value = s.ai[f] || ''
    $('#ollamaEnabled').checked = !!s.ai.ollamaEnabled
    for (const [f, has] of keyFields) {
      const input = $(`#${f}`)
      input.value = ''
      input.placeholder = s.ai[has] ? 'Saved — type to replace' : 'Not set'
    }
    renderLocalClaude(s.ai)
    $('#phoneEdits').checked = !!s.phone.allowEdits
    $('#closeToTray').checked = !!s.desktop?.closeToTray
    $('#notify').checked = !!s.desktop?.notify
    $('#warmUp').checked = !!s.desktop?.warmUp
    $('#openAtLogin').checked = !!s.desktop?.openAtLogin
    $('#desktopCard').classList.toggle('hidden', !desktop)
    const lock = !desktop
    document.querySelectorAll('#aiCard input, #aiCard select, #aiCard button, #phoneEdits').forEach(n => { n.disabled = lock })
    if (lock) $('#aiSaved').textContent = 'Settings can only be changed on the computer.'
    renderPhone()
    if (desktop && s.ai.ollamaEnabled) checkOllama()
  }

  // Claude Code on this computer: found and signed in → the apps use it, no key.
  function renderLocalClaude(ai) {
    const box = $('#localClaude')
    const lc = ai.localClaude || {}
    const again = btn('arrow-clockwise', 'Check again', 'ghost', guard(async () => {
      const r = await call('localClaude')
      if (r.restarted) toast(`Found it. The ${r.restarted} running app${r.restarted === 1 ? ' is' : 's are'} switching to it.`)
      await loadSettings(); checkSetup()
    }))
    if (!desktop) { box.replaceChildren(); return }
    if (lc.ready) {
      const inUse = ai.preferred === 'ClaudeLocal'
      box.className = 'local-claude ok'
      box.replaceChildren(ic('check-circle', 'fill'), el('div', {},
        el('b', {}, `Claude Code is on this computer and signed in${lc.version ? ` (${lc.version})` : ''}.`), ' ',
        inUse ? 'The apps use it — no key needed.' : 'Choose “Claude on this computer” above to use it with no key.'))
    } else if (lc.installed) {
      box.className = 'local-claude warn'
      box.replaceChildren(ic('warning', 'fill'), el('div', {},
        el('b', {}, 'Claude Code is installed but not signed in.'), ' Open Claude Code, sign in, then press Check again.'), again)
    } else {
      box.className = 'local-claude'
      box.replaceChildren(ic('info', 'fill'), el('div', {},
        el('b', {}, 'Have a Claude subscription?'), ' Install Claude Code and sign in, and the apps can use Claude with no key.',
        el('div', {}, el('button', { type: 'button', class: 'link-btn', onclick: guard(() => call('openUrl', 'https://claude.com/claude-code')) }, ic('download-simple'), 'Get Claude Code'))), again)
    }
  }

  async function checkOllama() {
    const state = $('#ollamaState')
    state.replaceChildren(ic('circle-notch', 'bold', 'spin'), ' Checking…')
    state.className = 'muted small'
    const st = await call('ollamaStatus', $('#ollamaUrl').value.trim()).catch(e => ({ running: false, error: e.message }))
    if (!st.running) { state.replaceChildren(ic('warning', 'bold'), ` ${st.error}`); state.className = 'small warn'; return }
    const list = $('#ollamaModels')
    list.replaceChildren(...st.models.map(m => el('option', { value: m })))
    const want = $('#ollamaModel').value.trim() || 'llama3.2'
    const has = st.models.some(m => m === want || m.split(':')[0] === want)
    state.className = has ? 'small ok' : 'small warn'
    state.replaceChildren(ic(has ? 'check-circle' : 'warning', 'bold'), ' ', st.models.length === 0
      ? 'Running, but no models yet. Run: ollama pull llama3.2'
      : has ? `Running · ${st.models.length} model${st.models.length === 1 ? '' : 's'} · “${want}” is ready`
        : `Running, but “${want}” isn’t pulled. Run: ollama pull ${want}`)
  }
  $('#ollamaCheck').addEventListener('click', guard(checkOllama))

  $('#saveAi').addEventListener('click', guard(async () => {
    const ai = { preferred: $('#aiPreferred').value }
    for (const f of ['anthropicModel', 'azureEndpoint', 'azureDeployment', 'openaiModel', 'ollamaUrl', 'ollamaModel']) ai[f] = $(`#${f}`).value.trim()
    ai.ollamaEnabled = $('#ollamaEnabled').checked
    if (ai.preferred === 'Ollama' && !ai.ollamaEnabled) { ai.ollamaEnabled = true; $('#ollamaEnabled').checked = true }
    for (const [f] of keyFields) { const v = $(`#${f}`).value.trim(); if (v) ai[f] = v }
    const saved = await call('saveSettings', { ai })
    $('#aiSaved').replaceChildren(ic('check-circle', 'fill'), ' Saved.')
    if (saved?.restarted) toast(`Saved. ${saved.restarted === 1 ? 'The open app is' : `The ${saved.restarted} open apps are`} switching to the new AI settings — it only takes a moment.`)
    setTimeout(() => { $('#aiSaved').textContent = '' }, 2500)
    loadSettings()
    checkSetup()
  }))
  $('#phoneEdits').addEventListener('change', guard(async e => {
    await call('saveSettings', { phone: { allowEdits: e.target.checked } })
    toast(e.target.checked ? 'Claude can edit files when asked from the phone.' : 'From the phone, Claude is read-only.')
  }))
  const desktopSaved = {
    warmUp: on => (on ? 'Getting every app ready now.' : 'Apps will start when you open them.'),
    openAtLogin: on => (on ? 'Atrium will open by itself when you sign in.' : 'Atrium won’t open by itself.'),
  }
  for (const f of ['closeToTray', 'notify', 'warmUp', 'openAtLogin']) {
    $(`#${f}`).addEventListener('change', guard(async e => {
      await call('saveSettings', { desktop: { [f]: e.target.checked } })
      toast(desktopSaved[f]?.(e.target.checked) || 'Saved.')
      refresh()
    }))
  }

  async function renderPhone() {
    const st = await call('phoneStatus').catch(() => null)
    const body = $('#phoneBody')
    if (!st) { body.replaceChildren(); return }
    if (!desktop) {
      body.replaceChildren(el('p', { class: 'pill live' }, ic('check-circle', 'fill'), 'This phone is paired.'))
      return
    }
    if (!st.on) {
      body.replaceChildren(el('div', { class: 'row' },
        btn('wifi-high', 'Turn on phone access', 'hot', guard(async () => { await call('phoneStart'); renderPhone() })),
        st.addresses.length ? null : el('span', { class: 'missing' }, ic('wifi-slash'), 'No Wi-Fi network found on this computer.'),
      ))
      return
    }
    body.replaceChildren(
      el('div', { class: 'pair' },
        el('div', { class: 'muted small' }, 'Pairing code'),
        el('div', { class: 'code' }, st.code),
        el('div', { class: 'muted small' }, 'Open this link on your phone (same Wi-Fi):'),
        ...st.links.map(l => el('div', { class: 'link' },
          el('span', {}, l),
          btn('copy', '', 'ghost', guard(async () => { await navigator.clipboard.writeText(l); toast('Link copied.') }), { title: 'Copy link' }))),
      ),
      el('div', { class: 'row' },
        btn('wifi-slash', 'Turn off phone access', 'stop', guard(async () => { await call('phoneStop'); renderPhone() })),
        el('span', { class: 'muted small' }, 'Turning it off and on again makes a new link, so old ones stop working.'),
      ),
    )
  }

  // ── Wiring ───────────────────────────────────────────────────────────────
  let pending = null
  onEvent(msg => {
    if (msg.type === 'apps') { clearTimeout(pending); pending = setTimeout(refresh, 150) }
    if (msg.type === 'claude') onClaude(msg.id, msg.ev)
    if (msg.type === 'tabs') { tabState = { active: msg.active, tabs: msg.tabs }; renderAppTabs(); requestAnimationFrame(reportStage) }
    if (msg.type === 'showLogs') {
      const a = apps.find(x => x.slug === msg.slug)
      if (a) { showTab('apps'); showLogs(a) }
    }
  })
  refresh()
  if (desktop) call('tabs').then(t => { tabState = t; renderAppTabs(); requestAnimationFrame(reportStage) }).catch(() => {})
  checkSetup()
  loadClaudeStatus()
  chatEmpty()
  // Desktop icons are loaded from the bundled Atrium asset by the main process.
  setInterval(refresh, 5000)
})()
