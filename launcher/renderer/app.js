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

  // Keep native keyboard and screen-reader behavior for immediate preferences.
  document.querySelectorAll('#desktopCard .check').forEach(label => {
    const input = label.querySelector('input')
    input.setAttribute('role', 'switch')
    label.classList.add('switch-row')
    const copy = el('span', { class: 'switch-copy' })
    for (const node of [...label.childNodes]) if (node !== input) copy.append(node)
    const hint = label.nextElementSibling
    if (hint?.matches('p.small')) copy.append(el('small', {}, hint.textContent))
    if (hint?.matches('p.small')) hint.remove()
    label.prepend(copy)
  })

  const preferredProvider = () => $('input[name="aiProvider"]:checked')?.value || 'ClaudeLocal'
  function showProvider() {
    const selected = preferredProvider()
    document.querySelectorAll('[data-provider]').forEach(box => { box.hidden = !box.dataset.provider.split(' ').includes(selected) })
    for (const id of ['anthropicKey', 'anthropicModel']) $(`#${id}`).closest('.field').hidden = selected === 'ClaudeLocal'
  }
  $('#aiPreferred').addEventListener('change', showProvider)
  showProvider()

  // Dropdowns: the native arrow is tiny and inconsistent, so each <select> gets
  // a wrapper with a Phosphor caret instead.
  document.querySelectorAll('select').forEach(sel => {
    const wrap = el('span', { class: 'select' })
    sel.replaceWith(wrap)
    wrap.append(sel, ic('caret-down'))
  })

  // ── Tabs ─────────────────────────────────────────────────────────────────
  let tabState = { active: null, tabs: [] } // apps open inside the launcher (see renderAppTabs)
  let currentTab = 'apps'
  const PAGES = {
    apps: ['Apps', 'Open any app — if it isn’t ready yet, it gets ready by itself.'],
    settings: ['Settings', 'The AI service the apps use, your data, integrations, this computer and phone access.'],
  }
  function showTab(name) {
    currentTab = name
    if (tabState.active) call('tab', null)
    document.querySelectorAll('.nav-item[data-tab]').forEach(b => b.classList.toggle('active', b.dataset.tab === name && !tabState.active))
    document.querySelectorAll('.panel').forEach(p => p.classList.toggle('active', p.id === `tab-${name}`))
    setHeader()
    if (name === 'settings') loadSettings()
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
    if (mod && ['1', '2'].includes(e.key)) { e.preventDefault(); showTab(['apps', 'settings'][Number(e.key) - 1]) }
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
  let apps = []      // the cards on the Apps page
  let allApps = []   // including the parts of Atrium itself (Cosmos)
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
      // On the phone: a ready app opens right here, through Atrium (remote.js
      // gives each app its own port on the computer's Wi-Fi address).
      if (st.kind === 'ready') {
        primary = el('a', { class: 'btn open', href: `${location.protocol}//${location.hostname}:${a.phonePort}${a.homePath || '/'}` }, ic('arrow-up-right'), 'Open')
      } else if (st.kind === 'starting') {
        primary = btn(ic('circle-notch', 'bold', 'spin'), 'Getting ready…', 'go', null, { disabled: true })
      } else {
        primary = btn(working ? ic('circle-notch', 'bold', 'spin') : ic('play', 'fill'), st.kind === 'problem' ? 'Try again' : 'Start', 'go', guard(() => launch(a)), { disabled: working })
      }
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
    if (st.kind === 'idle' && !missing) line = el('div', { class: 'status idle' }, ic('power'), 'Starts when you open it')
    if (st.kind === 'ready') line = el('div', { class: 'status ready' }, el('span', { class: 'live-dot' }), 'Ready to use')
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
          a.problem.fix && desktop ? el('div', {}, el('button', { type: 'button', class: 'link-btn', onclick: guard(() => call('openUrl', a.problem.fix.url)) }, ic('download-simple'), a.problem.fix.label)) : null,
          // Another program holds the app's port: Atrium never stops it by itself.
          // Only here, on the computer, and only after confirming.
          a.problem.portBusy && desktop ? el('div', {}, el('button', { type: 'button', class: 'link-btn', onclick: guard(async () => {
            const r = await call('freePort', a.slug)
            if (r?.stopped || r?.gone) { toast(r.gone ? 'It has already stopped.' : 'Stopped it. Starting the app…'); launch(a) }
          }) }, ic('stop-circle'), a.problem.portBusy.holders?.length === 1 ? `Stop ${a.problem.portBusy.holders[0].name.replace(/\.exe$/i, '')}` : 'Stop that program')) : null))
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
        // Stopping is for the computer only; a phone can start apps, never stop them.
        desktop && (isLive(a) || a.problem) && !alwaysOn ? { icon: 'power', label: 'Close app', danger: true, run: guard(() => act(a, 'stop', `${a.title} closed.`)) } : null,
        desktop && (isLive(a) || a.problem) ? '-' : null,
        { icon: 'push-pin', label: a.pinned ? 'Unpin' : 'Pin to the top', run: guard(async () => { await call('pin', a.slug, !a.pinned); a.pinned = !a.pinned; renderApps() }) },
        { icon: 'lifebuoy', label: 'Troubleshooting details', run: () => showLogs(a) },
      ])
    })

    const pin = btn('push-pin', '', 'pin-app', guard(async () => {
      await call('pin', a.slug, !a.pinned)
      a.pinned = !a.pinned
      renderApps()
    }), { title: a.pinned ? `Unpin ${a.title}` : `Pin ${a.title}`, 'aria-pressed': String(!!a.pinned) })
    if (primary?.tagName === 'BUTTON') primary.setAttribute('aria-label', `${primary.textContent.trim()} ${a.title}`)
    return el('article', { class: `app ${st.kind}${a.pinned ? ' is-pinned' : ''}`, 'data-app': a.slug, style: { '--c1': c1, '--c2': c2 } },
      el('div', { class: 'app-head' },
        el('div', { class: 'app-icon' }, ic(a.icon || 'squares-four', 'fill')),
        el('div', { class: 'card-tools' }, pin, more),
      ),
      el('div', { class: 'app-title' }, el('h3', {}, a.title)),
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

  let lastGridState = ''
  function renderApps() {
    const q = $('#search').value.trim().toLowerCase()
    const counts = { all: apps.length, running: apps.filter(isReady).length, pinned: apps.filter(a => a.pinned).length }
    $('#countAll').textContent = counts.all
    $('#workspaceTotal').textContent = counts.all
    $('#countRunning').textContent = counts.running
    $('#countPinned').textContent = counts.pinned
    document.querySelectorAll('#filters .chip').forEach(c => {
      c.classList.toggle('active', c.dataset.filter === filter)
      c.setAttribute('role', 'tab')
      c.setAttribute('aria-selected', String(c.dataset.filter === filter))
    })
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
    // Polling should not remove the focused button or restart hover feedback.
    const gridState = JSON.stringify([shown, [...busy], alwaysOn])
    if (gridState !== lastGridState) {
      const focused = document.activeElement
      const focusedSlug = focused?.closest('[data-app]')?.dataset.app
      const buttonIndex = focusedSlug ? [...focused.closest('[data-app]').querySelectorAll('button')].indexOf(focused) : -1
      $('#grid').replaceChildren(...shown.map(appCard))
      lastGridState = gridState
      if (buttonIndex >= 0) {
        const card = [...$('#grid').children].find(node => node.dataset.app === focusedSlug)
        card?.querySelectorAll('button')[buttonIndex]?.focus({ preventScroll: true })
      }
    }

    const empty = $('#gridEmpty')
    empty.classList.toggle('hidden', shown.length > 0 || apps.length === 0)
    if (!shown.length) {
      const [icon, text] = q ? ['magnifying-glass', `No app matches “${q}”.`]
        : filter === 'running' ? ['moon-stars', 'No apps are ready yet.']
        : ['push-pin', 'Nothing pinned yet. Use ⋯ → Pin to the top on the apps you use most.']
      empty.replaceChildren(ic(icon, 'regular'), el('p', {}, text))
    }
  }

  let refreshing = false
  async function refresh() {
    if (refreshing) return
    refreshing = true
    try {
      const [list, warm] = await Promise.all([call('apps'), desktop ? call('warmup').catch(() => null) : null])
      allApps = list
      apps = list.filter(a => !a.builtIn)
      renderApps()
      renderKnowledge()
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
            el('div', { class: 'progress' }, el('span', { style: { width: st.kind === 'ready' ? '92%' : `${(st.step || 1) * 25}%` } })),
            // Running already: only its page is loading (Atrium shows it once it has settled).
            el('span', {}, st.kind === 'ready' ? `Opening ${a.title}…` : st.kind === 'starting' ? st.text.replace(' — it opens by itself…', '…') : 'Getting it ready…'))))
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
          btn('arrow-right', 'Set up AI', 'hot', () => window.AtriumSetup.open())))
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

  // ── Settings ─────────────────────────────────────────────────────────────
  const keyFields = [['anthropicKey', 'hasAnthropicKey'], ['azureKey', 'hasAzureKey'], ['openaiKey', 'hasOpenaiKey']]

  async function loadSettings() {
    const s = await call('settings').catch(e => { toast(e.message, true); return null })
    if (!s) return
    document.querySelectorAll('input[name="aiProvider"]').forEach(input => { input.checked = input.value === s.ai.preferred })
    showProvider()
    // A model saved before (or typed by hand) that the list doesn't have still shows, and stays chosen.
    const model = s.ai.anthropicModel || '', pick = $('#anthropicModel')
    if (model && ![...pick.options].some(o => o.value === model)) pick.append(el('option', { value: model }, model))
    for (const f of ['anthropicModel', 'azureEndpoint', 'azureDeployment', 'openaiModel', 'ollamaUrl', 'ollamaModel']) $(`#${f}`).value = s.ai[f] || ''
    $('#ollamaEnabled').checked = !!s.ai.ollamaEnabled
    for (const [f, has] of keyFields) {
      const input = $(`#${f}`)
      input.value = ''
      input.placeholder = s.ai[has] ? 'Saved — type to replace' : 'Not set'
    }
    renderLocalClaude(s.ai)
    $('#closeToTray').checked = !!s.desktop?.closeToTray
    $('#notify').checked = !!s.desktop?.notify
    $('#warmUp').checked = !!s.desktop?.warmUp
    $('#openAtLogin').checked = !!s.desktop?.openAtLogin
    $('#desktopCard').classList.toggle('hidden', !desktop)
    const lock = !desktop
    document.querySelectorAll('#aiCard input, #aiCard select, #aiCard button').forEach(n => { n.disabled = lock })
    if (lock) $('#aiSaved').textContent = 'Settings can only be changed on the computer.'
    renderPhone()
    renderData()
    renderMcp()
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

  // ── Your data ──────────────────────────────────────────────────────────
  // Where every app's SQLite database and saved files live, how big each is,
  // and where files saved from the apps go — with open, move and clear.
  const fmtSize = n => n < 1024 ? `${n} B` : n < 1024 ** 2 ? `${Math.round(n / 1024)} KB` : n < 1024 ** 3 ? `${(n / 1024 ** 2).toFixed(1)} MB` : `${(n / 1024 ** 3).toFixed(2)} GB`
  let showEachApp = false
  // Settings sections as tabs: AI, Your data, This computer, Phone. The last
  // one opened is remembered; sections a phone can't use aren't offered there.
  const SECTIONS = ['aiCard', 'knowledgeCard', 'dataCard', 'mcpCard', 'desktopCard', 'phoneCard']
  const offered = id => desktop || !['dataCard', 'mcpCard', 'desktopCard'].includes(id)
  function showSection(id) {
    if (!SECTIONS.includes(id) || !offered(id)) id = 'aiCard'
    try { localStorage.setItem('launcher.settingsSection', id) } catch { /* private mode */ }
    document.querySelectorAll('#settingsTabs .chip').forEach(b => {
      b.classList.toggle('hidden', !offered(b.dataset.section))
      b.classList.toggle('active', b.dataset.section === id)
      b.setAttribute('aria-selected', String(b.dataset.section === id))
    })
    for (const s of SECTIONS) $(`#${s}`).classList.toggle('section-off', s !== id)
    if (id === 'knowledgeCard') { renderKnowledge(true); loadKnowledgeFolders() }
  }

  // ── Knowledge: folders on this computer read into the graph ────────────
  // A summary row above the graph, and an "Add folders" modal to choose as
  // many folders as you like (browse, or paste a path), then save. Cosmos
  // reads them in the background; progress shows here and the graph fills in.
  let kfView = null
  let kfTimer = null
  let kfPollUntil = 0
  const ago = iso => {
    if (!iso) return ''
    const s = Math.max(1, Math.round((Date.now() - new Date(iso).getTime()) / 1000))
    return s < 60 ? 'just now' : s < 3600 ? `${Math.round(s / 60)} min ago` : s < 86400 ? `${Math.round(s / 3600)} h ago` : new Date(iso).toLocaleDateString()
  }
  const baseName = p => p.replace(/[\\/]+$/, '').split(/[\\/]/).pop() || p

  async function loadKnowledgeFolders() {
    const holder = $('#knowledgeFolders')
    if (!holder) return
    if (!desktop) { holder.classList.add('hidden'); return }
    try { kfView = await call('knowledgeFolders') } catch { return }
    renderKnowledgeFolders()
    clearTimeout(kfTimer)
    const reading = kfView.status?.running || Date.now() < kfPollUntil
    if (reading && !$('#knowledgeCard').classList.contains('section-off')) kfTimer = setTimeout(loadKnowledgeFolders, 2000)
  }

  function renderKnowledgeFolders() {
    const v = kfView
    const st = v?.status
    const folders = v?.folders || []
    const total = folders.reduce((n, f) => n + (f.files || 0), 0)
    let line
    if (!folders.length) line = 'Add folders from your computer — notes, documents, an Obsidian vault — and everything in them joins the graph.'
    else if (st?.running) line = `Reading your folders… ${st.filesFound.toLocaleString()} files found${st.filesRead ? `, ${st.filesRead.toLocaleString()} read` : ''}`
    else if (Date.now() < kfPollUntil) line = 'Starting to read your folders…'
    else line = `${folders.length} ${folders.length === 1 ? 'folder' : 'folders'} · ${total.toLocaleString()} files${st?.finishedAt ? ` · read ${ago(st.finishedAt)}` : ''}`
    $('#knowledgeFolders').replaceChildren(...[
      el('div', { class: 'kf-bar' },
        el('div', { class: 'kf-summary' },
          ic(st?.running ? 'circle-notch' : 'folders', 'regular', st?.running ? 'spin' : ''),
          el('span', {}, line)),
        el('div', { class: 'kf-actions' },
          folders.length ? btn('arrows-clockwise', 'Read again', 'secondary', async () => { kfPollUntil = Date.now() + 15000; await call('knowledgeReadNow'); loadKnowledgeFolders() }, { disabled: !!st?.running }) : null,
          btn('folder-plus', folders.length ? 'Add or remove folders' : 'Add folders', 'primary', openFolderDialog))),
      folders.length ? el('div', { class: 'kf-chips' }, folders.map(f =>
        el('button', {
          class: `kf-chip${f.error || !f.exists ? ' warn' : ''}`, type: 'button', title: f.error ? `${f.path}\n${f.error}` : `${f.path}\nClick to open the folder`,
          onclick: () => call('knowledgeOpenFolder', f.path).catch(() => {}),
        }, ic(f.error || !f.exists ? 'warning' : 'folder', 'fill'), el('span', {}, baseName(f.path)),
          f.files != null && !f.error ? el('small', {}, f.files.toLocaleString()) : null))) : null,
      st?.message && !st.running && /Stopped|stopped part-way|Open the knowledge/.test(st.message) ? el('p', { class: 'kf-note' }, st.message) : null,
    ].filter(Boolean))
  }

  // The modal: a working list you can add to and trim, saved in one go.
  function openFolderDialog() {
    const dlg = $('#folderDialog')
    let draft = (kfView?.folders || []).map(f => ({ path: f.path, ok: f.exists, error: f.exists ? null : 'This folder can’t be found right now.' }))
    let pasteError = ''
    const add = async paths => {
      for (const p of paths) {
        if (draft.some(d => d.path.toLowerCase() === p.toLowerCase())) continue
        const c = await call('knowledgeCheckFolder', p).catch(e => ({ ok: false, error: e.message }))
        if (c.ok) draft.push({ path: c.path, ok: true })
        else return c.error
      }
      return ''
    }
    const render = () => {
      const input = el('input', { type: 'text', class: 'kf-paste', placeholder: 'Or paste a folder path, e.g. C:\\Users\\you\\Documents\\Notes', 'aria-label': 'Folder path',
        onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); addTyped() } } })
      const addTyped = async () => {
        const v = input.value.trim()
        if (!v) return
        pasteError = await add([v])
        render()
        if (!pasteError) $('#folderDialog .kf-paste')?.focus()
      }
      const saveable = draft.filter(d => d.ok)
      dlg.replaceChildren(
        el('form', { method: 'dialog', class: 'kf-dialog', onsubmit: e => e.preventDefault() },
          el('header', {},
            el('h2', {}, ic('folders'), 'Folders for your knowledge graph'),
            el('p', { class: 'muted' }, 'Everything inside these folders — and the folders inside them — becomes notes in your graph. Files are only read, never changed.'),
            btn('x', null, 'ghost kf-close', () => dlg.close(), { title: 'Close' })),
          el('div', { class: 'kf-list' },
            draft.length ? draft.map((d, i) => el('div', { class: `kf-row${d.ok ? '' : ' bad'}` },
              ic(d.ok ? 'folder' : 'warning', 'fill'),
              el('div', { class: 'kf-path' }, el('b', {}, baseName(d.path)), el('small', {}, d.path), d.error ? el('em', {}, d.error) : null),
              btn('trash', null, 'ghost', () => { draft.splice(i, 1); render() }, { title: `Remove ${baseName(d.path)}` })))
              : el('div', { class: 'kf-empty' }, ic('folder-dashed'), el('span', {}, 'No folders yet. Browse for one or more below.'))),
          el('div', { class: 'kf-add' },
            btn('folder-open', 'Browse for folders…', 'secondary', async () => {
              const picked = await call('knowledgePickFolders').catch(() => [])
              if (picked.length) { pasteError = await add(picked); render() }
            }),
            input,
            btn('plus', 'Add', 'secondary', addTyped)),
          pasteError ? el('p', { class: 'kf-error', role: 'alert' }, ic('warning-circle', 'fill'), pasteError) : null,
          el('p', { class: 'kf-hint' }, ic('info'),
            'Reads Markdown, text, Word, PDF and web pages. An Obsidian vault keeps its [[links]] and #tags. Hidden folders, app folders like node_modules, and files over 25 MB are skipped.'),
          el('footer', {},
            el('span', { class: 'muted' }, `${saveable.length} ${saveable.length === 1 ? 'folder' : 'folders'}`),
            btn(null, 'Cancel', 'secondary', () => dlg.close()),
            btn('check', 'Save and read', 'primary', async e => {
              e.currentTarget.disabled = true
              try {
                kfView = await call('knowledgeSaveFolders', saveable.map(d => d.path))
                kfPollUntil = Date.now() + 20000
                dlg.close()
                toast(saveable.length ? `Reading ${saveable.length} ${saveable.length === 1 ? 'folder' : 'folders'} into your graph…` : 'Folders removed from your graph.')
                loadKnowledgeFolders()
              } catch (err) { toast(err.message, true); e.currentTarget.disabled = false }
            }))))
    }
    render()
    if (!dlg.open) dlg.showModal()
  }

  // ── Knowledge: the Cosmos graph, shown inside Settings ─────────────────
  // Cosmos runs like any app (kept ready by warm-up) but has no card: it is
  // shown here. The frame is made once and kept, so switching tabs is instant.
  let knowledgeAsked = false
  function renderKnowledge(opening = false) {
    const card = $('#knowledgeCard')
    if (!card || (!opening && card.classList.contains('section-off'))) return
    const a = allApps.find(x => x.slug === 'cosmos')
    const holder = $('#knowledgeFrame')
    if (!a) { holder.replaceChildren(el('p', { class: 'muted knowledge-wait' }, 'The knowledge graph isn’t installed with this copy of Atrium.')); return }
    if (isReady(a)) {
      if (holder.querySelector('iframe')) return
      const src = desktop
        ? `http://localhost:${a.uiPort || a.fePort}/cosmos?embed=1`
        : `${location.protocol}//${location.hostname}:${a.phonePort}/cosmos?embed=1`
      holder.replaceChildren(el('iframe', { src, title: 'Your knowledge graph', allow: 'microphone; clipboard-write' }))
      return
    }
    holder.replaceChildren(el('div', { class: 'knowledge-wait' }, ic('hourglass'), a.problem?.title || 'Getting your knowledge graph ready…'))
    if (!knowledgeAsked && a.backend !== 'starting' && a.frontend !== 'starting') {
      knowledgeAsked = true
      call('start', 'cosmos').catch(() => {})
    }
  }
  document.querySelectorAll('#settingsTabs .chip').forEach(b => b.addEventListener('click', () => showSection(b.dataset.section)))
  showSection((() => { try { return localStorage.getItem('launcher.settingsSection') } catch { return null } })() || 'aiCard')

  // ── Integrations: MCP servers ───────────────────────────────────────────
  // Set up once here; Atrium connects and gives each allowed app the tools
  // through its gateway (mcp.js). Secrets come back masked as ••••••.
  let mcpEditing = null // a server being added or edited, or null
  const MCP_EXAMPLES = {
    command: { name: 'Files', command: 'npx', args: '-y @modelcontextprotocol/server-filesystem C:\\Users\\you\\Documents', env: '' },
    url: { name: 'My server', url: 'https://example.com/mcp', headers: 'Authorization: Bearer your-token' },
  }
  async function renderMcp() {
    const body = $('#mcpBody')
    if (!desktop) { body.replaceChildren(); return }
    const view = await call('mcpList').catch(e => { toast(e.message, true); return null })
    if (!view) return
    const appName = slug => apps.find(a => a.slug === slug)?.title || slug
    const who = s => s.apps === 'all' ? 'All apps' : s.apps.length ? s.apps.map(appName).join(', ') : 'No apps yet'
    const statusLine = s => !s.enabled ? el('span', { class: 'mcp-state off' }, ic('pause-circle'), 'Off')
      : s.status?.state === 'connected' ? el('span', { class: 'mcp-state ok' }, ic('check-circle', 'fill'), `Connected · ${s.status.tools} tool${s.status.tools === 1 ? '' : 's'}`)
      : s.status?.state === 'error' ? el('span', { class: 'mcp-state bad' }, ic('warning-circle', 'fill'), s.status.error)
      : el('span', { class: 'mcp-state' }, ic('circle-dashed'), 'Not tested yet')
    const list = view.servers.map(s => el('div', { class: 'mcp-server' },
      el('span', { class: 'mcp-icon' }, ic(s.type === 'url' ? 'globe' : 'terminal-window')),
      el('div', { class: 'mcp-text' },
        el('b', {}, s.name),
        el('span', { class: 'muted small' }, s.type === 'url' ? s.url : `${s.command} ${s.args}`.trim()),
        el('span', { class: 'small' }, statusLine(s), el('span', { class: 'muted' }, ` · ${who(s)}`))),
      el('div', { class: 'mcp-actions' },
        btn('plugs-connected', 'Test', 'neutral', guard(async () => {
          const r = await call('mcpTest', { ...s })
          toast(r.ok ? `${s.name} works — ${r.tools.length} tool${r.tools.length === 1 ? '' : 's'}.` : r.error, !r.ok)
          renderMcp()
        })),
        btn('pencil-simple', '', 'neutral', () => { mcpEditing = { ...s }; renderMcp() }, { title: `Edit ${s.name}` }),
        btn(s.enabled ? 'pause' : 'play', '', 'neutral', guard(async () => { await call('mcpSave', { ...s, enabled: !s.enabled }); renderMcp() }), { title: s.enabled ? 'Turn off' : 'Turn on' }),
        btn('trash', '', 'stop', guard(async () => { if (confirm(`Remove ${s.name}? Apps will no longer see its tools.`)) { await call('mcpRemove', s.id); renderMcp() } }), { title: `Remove ${s.name}` }))))
    body.replaceChildren(...[
      ...(list.length ? list : [el('p', { class: 'mcp-empty muted' }, 'No servers yet.')]),
      mcpEditing ? mcpForm() : el('div', { class: 'row' }, btn('plus', 'Add a server', 'primary', () => { mcpEditing = { type: 'command', enabled: true, apps: 'all', name: '', command: '', args: '', env: '', url: '', headers: '' }; renderMcp() })),
      view.gateway ? el('p', { class: 'muted small mcp-note' }, ic('info'), ` Apps reach these through Atrium at ${view.gateway} with their own key (AtriumMcp__Url, AtriumMcp__Token) — each sees only the servers it’s allowed.`) : null,
      exposeSection(view.expose),
    ].filter(Boolean))
  }

  // Atrium as an MCP server, for other AI tools (Claude Code, Claude Desktop, Cursor…).
  function exposeSection(x) {
    const copy = (text, what) => btn('copy', '', 'neutral', guard(async () => { await navigator.clipboard.writeText(text); toast(`${what} copied.`) }), { title: `Copy ${what.toLowerCase()}` })
    const set = o => guard(async () => { await call('mcpExpose', o); renderMcp() })
    const head = [
      el('h3', { class: 'data-sub' }, ic('broadcast'), 'Let other AI tools use Atrium'),
      el('p', { class: 'muted small' }, 'Turn this on and AI tools on this computer — Claude Code, Claude Desktop, Cursor or your own agents — can list and open Atrium’s apps and use PDF Services’ tools (convert, OCR, merge, compress, redact…) on the files in your saved-files folder.'),
      el('label', { class: 'check' }, el('input', { type: 'checkbox', checked: x.enabled, onchange: e => set({ enabled: e.target.checked })() }), ' Let AI tools on this computer use Atrium'),
    ]
    if (!x.enabled) return el('div', { class: 'mcp-expose' }, ...head)
    const claudeCode = `claude mcp add --transport http atrium ${x.url} --header "Authorization: Bearer ${x.key}"`
    const json = JSON.stringify({ mcpServers: { atrium: { type: 'http', url: x.url, headers: { Authorization: `Bearer ${x.key}` } } } }, null, 2)
    return el('div', { class: 'mcp-expose' }, ...head,
      x.error ? el('div', { class: 'flow-note warn' }, ic('warning'), el('div', {}, x.error)) : null,
      el('div', { class: 'path-row' }, el('code', { class: 'path' }, x.url), copy(x.url, 'Address')),
      el('div', { class: 'path-row' }, el('code', { class: 'path' }, `Key: ${x.key.slice(0, 6)}••••••••${x.key.slice(-4)}`), copy(x.key, 'Key'),
        btn('arrows-clockwise', 'New key', 'neutral', guard(async () => { if (confirm('Make a new key? Tools using the old one will need the new one.')) { await call('mcpExpose', { newKey: true }); renderMcp() } }))),
      el('details', { class: 'flow-where' }, el('summary', {}, ic('terminal-window'), 'Claude Code — run this once in a terminal'),
        el('div', { class: 'flow-cmd' }, el('code', {}, claudeCode), copy(claudeCode, 'Command'))),
      el('details', { class: 'flow-where' }, el('summary', {}, ic('brackets-curly'), 'Other tools — add this to their MCP settings (e.g. .mcp.json)'),
        el('pre', { class: 'mcp-json' }, json), copy(json, 'Settings')),
      el('label', { class: 'check' }, el('input', { type: 'checkbox', checked: x.shareConnected, onchange: e => set({ shareConnected: e.target.checked })() }), ' Also share the servers connected above'),
      el('p', { class: 'muted small' }, ic('lock-simple'), ' Only programs on this computer can reach it, and only with the key.'))
  }
  function mcpForm() {
    const s = mcpEditing
    const field = (label, key, attrs = {}, help) => el('label', { class: 'field' }, label,
      attrs.rows ? el('textarea', { rows: attrs.rows, placeholder: attrs.placeholder || '', oninput: e => { s[key] = e.target.value } }, s[key] || '')
        : el('input', { value: s[key] || '', placeholder: attrs.placeholder || '', oninput: e => { s[key] = e.target.value } }),
      help ? el('span', { class: 'muted small' }, help) : null)
    const ex = MCP_EXAMPLES[s.type]
    const chooseApps = s.apps !== 'all'
    return el('div', { class: 'mcp-form' },
      el('h3', {}, s.id ? `Edit ${s.name}` : 'Add a server'),
      el('div', { class: 'seg' },
        ...[['command', 'terminal-window', 'A program on this computer'], ['url', 'globe', 'A web address']].map(([t, icon, label]) =>
          el('button', { type: 'button', class: s.type === t ? 'on' : '', onclick: () => { s.type = t; renderMcp() } }, ic(icon), label))),
      field('Name', 'name', { placeholder: ex.name }, 'How it shows up here and to the apps.'),
      ...(s.type === 'command' ? [
        field('Program', 'command', { placeholder: ex.command }, 'Most MCP servers start with npx (Node.js) or uvx (Python). Their instructions say which.'),
        field('Arguments', 'args', { placeholder: ex.args }),
        field('Environment (optional, one per line)', 'env', { rows: 3, placeholder: 'API_KEY=…' }, 'Keys the server needs. Kept on this computer; shown as •••••• once saved.'),
      ] : [
        field('Address', 'url', { placeholder: ex.url }, 'The server’s MCP address — it usually ends in /mcp or /sse.'),
        field('Headers (optional, one per line)', 'headers', { rows: 2, placeholder: ex.headers }, 'For a server that needs a key. Kept on this computer; shown as •••••• once saved.'),
      ]),
      el('div', { class: 'field' }, 'Which apps can use it',
        el('div', { class: 'seg' },
          el('button', { type: 'button', class: chooseApps ? '' : 'on', onclick: () => { s.apps = 'all'; renderMcp() } }, 'All apps'),
          el('button', { type: 'button', class: chooseApps ? 'on' : '', onclick: () => { s.apps = []; renderMcp() } }, 'Only the ones I pick')),
        chooseApps ? el('div', { class: 'mcp-apps' }, ...apps.map(a => el('label', { class: 'check' },
          el('input', { type: 'checkbox', checked: s.apps.includes(a.slug), onchange: e => { s.apps = e.target.checked ? [...s.apps, a.slug] : s.apps.filter(x => x !== a.slug) } }), ` ${a.title}`))) : null),
      el('div', { class: 'row' },
        btn('floppy-disk', 'Save', 'primary', guard(async () => { await call('mcpSave', s); mcpEditing = null; toast('Saved.'); renderMcp() })),
        btn('plugs-connected', 'Test', 'neutral', guard(async () => {
          const r = await call('mcpTest', s)
          toast(r.ok ? `It works — ${r.tools.length} tool${r.tools.length === 1 ? '' : 's'}: ${r.tools.slice(0, 4).map(t => t.name).join(', ')}${r.tools.length > 4 ? '…' : ''}` : r.error, !r.ok)
        })),
        btn('x', 'Cancel', 'neutral', () => { mcpEditing = null; renderMcp() })))
  }

  async function renderData() {
    const body = $('#dataBody')
    if (!desktop) { $('#dataCard').classList.add('hidden'); return }
    const d = await call('dataInfo').catch(e => { toast(e.message, true); return null })
    if (!d) return
    const pathRow = (dir, actions) => el('div', { class: 'path-row' }, el('code', { class: 'path', title: dir }, dir), el('div', { class: 'path-actions' }, ...actions))
    const withApps = d.apps.filter(a => a.size > 0)
    body.replaceChildren(...[
      pathRow(d.dir, [
        btn('folder-open', 'Open', 'neutral', guard(() => call('openFolder', 'data'))),
        btn('arrows-left-right', 'Move…', 'neutral', guard(async () => {
          const r = await call('moveDataFolder')
          if (r.moved) { toast('Your data has moved. The apps are getting ready again.'); renderData(); refresh() }
        })),
      ]),
      el('div', { class: 'data-total' },
        el('span', {}, el('b', {}, fmtSize(d.total)), ` saved by ${withApps.length} of ${d.apps.length} apps`),
        el('button', { type: 'button', class: 'link-btn', onclick: () => { showEachApp = !showEachApp; renderData() } },
          ic(showEachApp ? 'caret-up' : 'caret-down'), showEachApp ? 'Hide the list' : 'See each app')),
      showEachApp ? el('ul', { class: 'data-apps' }, ...d.apps.slice().sort((x, y) => y.size - x.size).map(a => el('li', {},
        el('span', { class: 'data-dot', style: { '--c1': a.palette?.[0] || '#158a92' } }, ic(a.icon || 'squares-four', 'fill')),
        el('span', { class: 'data-name' }, a.title),
        el('span', { class: 'data-size' }, a.size ? fmtSize(a.size) : 'Nothing saved'),
        btn('folder-open', '', 'neutral', guard(() => call('openFolder', a.slug)), { title: `Open ${a.title}’s folder` }),
        btn('trash', '', 'stop', guard(async () => {
          const r = await call('clearAppData', a.slug)
          if (r.cleared) { toast(`${a.title}’s data is cleared.`); renderData() }
        }), { title: `Clear everything ${a.title} has saved`, disabled: !a.size })))) : null,
      el('div', { class: 'row' },
        btn('trash', 'Clear everything…', 'stop', guard(async () => {
          const r = await call('clearAllData')
          if (r.cleared) { toast('Everything the apps saved is cleared. They’re getting ready again.'); renderData(); refresh() }
        }), { disabled: !d.total }),
        el('span', { class: 'muted small' }, 'Your settings and AI keys are kept.')),
      el('h3', { class: 'data-sub' }, ic('download-simple'), 'Files you save from the apps'),
      el('p', { class: 'muted small' }, 'Converted PDFs, business cards, exports and anything else you download from an app go here:'),
      pathRow(d.downloads.dir, [
        btn('folder-open', 'Open', 'neutral', guard(() => call('openFolder', 'downloads'))),
        btn('pencil-simple', 'Change…', 'neutral', guard(async () => {
          const r = await call('chooseDownloads')
          if (r.changed) { toast('Saved files will go there from now on.'); renderData() }
        })),
      ]),
      el('label', { class: 'check switch-row' },
        el('span', { class: 'switch-copy' }, 'Ask where to save each file', el('small', {}, 'Choose a destination each time you download.')),
        el('input', { type: 'checkbox', role: 'switch', checked: d.downloads.ask, onchange: guard(async e => {
          const input = e.target
          input.disabled = true
          try {
            await call('saveSettings', { downloads: { ask: input.checked } })
            toast(input.checked ? 'You’ll be asked where to save each file.' : 'Files will be saved straight into that folder.')
          } catch (error) { input.checked = !input.checked; throw error }
          finally { input.disabled = false }
        }) }),
      ),
    ].filter(Boolean)) // (the per-app list is left out when it's collapsed)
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
    const ai = { preferred: preferredProvider() }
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
  const desktopSaved = {
    warmUp: on => (on ? 'Getting every app ready now.' : 'Apps will start when you open them.'),
    openAtLogin: on => (on ? 'Atrium will open by itself when you sign in.' : 'Atrium won’t open by itself.'),
  }
  for (const f of ['closeToTray', 'notify', 'warmUp', 'openAtLogin']) {
    $(`#${f}`).addEventListener('change', guard(async e => {
      const input = e.target
      input.disabled = true
      try {
        await call('saveSettings', { desktop: { [f]: input.checked } })
        toast(desktopSaved[f]?.(input.checked) || 'Saved.')
        refresh()
      } catch (error) { input.checked = !input.checked; throw error }
      finally { input.disabled = false }
    }))
  }

  async function renderPhone() {
    const st = await call('phoneStatus').catch(() => null)
    const body = $('#phoneBody')
    if (!st) { body.replaceChildren(); return }
    if (!desktop) {
      body.replaceChildren(el('div', { class: 'row' },
        el('p', { class: 'pill live' }, ic('check-circle', 'fill'), 'This phone is paired.'),
        btn('sign-out', 'Unpair this phone', 'ghost', guard(async () => {
          await fetch('/unpair', { method: 'POST', credentials: 'same-origin' })
          location.reload()
        }))))
      return
    }
    const when = t => new Date(t).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })
    const devices = (st.devices || []).length
      ? el('div', { class: 'devices' },
          el('div', { class: 'muted small' }, 'Paired devices'),
          ...st.devices.map(d => el('div', { class: 'link' },
            el('span', {}, el('b', {}, d.name), ` — paired ${when(d.createdAt)}, last used ${when(d.lastSeen)}, until ${when(d.expiresAt)}`),
            btn('x-circle', 'Revoke', 'ghost', guard(async () => { await call('phoneRevoke', d.id); toast(`${d.name} can no longer connect.`); renderPhone() })))))
      : el('p', { class: 'muted small' }, 'No devices paired yet.')
    if (!st.on) {
      // Off by default. On, it listens on ONE network address — the one chosen here.
      const pick = el('select', { id: 'phoneAddress', 'aria-label': 'Network to use' },
        ...st.interfaces.map(i => el('option', { value: i.address }, `${i.address} (${i.name})`)))
      body.replaceChildren(
        el('div', { class: 'row' },
          st.interfaces.length > 1 ? pick : null,
          btn('wifi-high', 'Turn on phone access', 'hot', guard(async () => { await call('phoneStart', st.interfaces.length > 1 ? pick.value : st.interfaces[0]?.address); renderPhone() }), { disabled: !st.interfaces.length }),
          st.interfaces.length ? null : el('span', { class: 'missing' }, ic('wifi-slash'), 'No Wi-Fi network found on this computer.'),
        ),
        el('p', { class: 'muted small' }, 'Phone access is off until you turn it on here. It uses HTTPS with a certificate Atrium makes for this computer; your phone will warn that it doesn’t recognise it — check the fingerprint shown here before you accept.'),
        devices,
      )
      return
    }
    body.replaceChildren(
      el('div', { class: 'pair' },
        el('div', { class: 'muted small' }, 'On your phone (same Wi-Fi), open:'),
        el('div', { class: 'link' },
          el('span', {}, st.url),
          btn('copy', '', 'ghost', guard(async () => { await navigator.clipboard.writeText(st.pairLink || st.url); toast('Link copied.') }), { title: 'Copy link (with the pairing code)' })),
        st.code
          ? [el('div', { class: 'muted small' }, `Pairing code — works once, until ${new Date(st.codeExpiresAt).toLocaleTimeString([], { timeStyle: 'short' })}`),
             el('div', { class: 'code' }, st.code)]
          : el('div', { class: 'muted small' }, 'No pairing code right now (it was used, expired, or too many wrong codes were tried).'),
        btn('arrows-clockwise', st.code ? 'New code' : 'Make a pairing code', 'ghost', guard(async () => { await call('phoneNewCode'); renderPhone() })),
        el('div', { class: 'muted small' }, 'Certificate fingerprint (SHA-256) — the phone’s certificate details must show exactly this:'),
        el('div', { class: 'fingerprint', style: { fontFamily: 'ui-monospace, monospace', fontSize: '12px', wordBreak: 'break-all' } }, st.fingerprint || ''),
      ),
      devices,
      el('div', { class: 'row' },
        btn('wifi-slash', 'Turn off phone access', 'stop', guard(async () => { await call('phoneStop'); renderPhone() })),
        el('span', { class: 'muted small' }, `Listening on ${st.address} only.`),
      ),
    )
  }

  // ── Wiring ───────────────────────────────────────────────────────────────
  let pending = null
  onEvent(msg => {
    if (msg.type === 'apps') { clearTimeout(pending); pending = setTimeout(refresh, 150) }
    if (msg.type === 'phone' && desktop) renderPhone()
    if (msg.type === 'tabs') { tabState = { active: msg.active, tabs: msg.tabs }; renderAppTabs(); requestAnimationFrame(reportStage) }
    if (msg.type === 'showLogs') {
      const a = apps.find(x => x.slug === msg.slug)
      if (a) { showTab('apps'); showLogs(a) }
    }
  })
  refresh()
  if (desktop) call('tabs').then(t => { tabState = t; renderAppTabs(); requestAnimationFrame(reportStage) }).catch(() => {})
  checkSetup()
  // "Let's get you started" (setup-flow.js): opens by itself on a first run
  // with no AI set up; always reachable from Setup & help.
  window.AtriumSetup.mount({
    el, ic, btn, call, toast, guard,
    getApps: () => apps,
    launch: a => launch(a),
    showApps: () => showTab('apps'),
    leaveApp: () => (tabState.active ? call('tab', null) : null),
  })
  if (desktop) {
    $('#setupNav').addEventListener('click', () => window.AtriumSetup.open())
    // Going anywhere else from the sidebar leaves the setup screen.
    document.querySelector('.sidebar').addEventListener('click', e => {
      if (!e.target.closest('#setupNav') && e.target.closest('button, a')) window.AtriumSetup.close()
    }, true)
    $('#runSetup').addEventListener('click', () => window.AtriumSetup.open())
    window.AtriumSetup.open({ firstRun: true })
  } else {
    $('#setupNav').classList.add('hidden'); $('#runSetup').classList.add('hidden')
  }
  // Desktop icons are loaded from the bundled Atrium asset by the main process.
  setInterval(refresh, 5000)
})()
