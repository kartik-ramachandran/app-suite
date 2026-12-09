// Screen / window picker (see capture-picker.js). Lists what can be shared,
// one tab for screens and one for windows; double-click or Share picks it.
(async () => {
  const $ = s => document.querySelector(s)
  let kind = 'screen'
  let chosen = null
  let sources = []

  const render = () => {
    const grid = $('#grid')
    grid.replaceChildren()
    const list = sources.filter(s => s.kind === kind)
    if (!list.length) {
      const p = document.createElement('p')
      p.className = 'empty'
      p.textContent = kind === 'screen' ? 'No screens found.' : 'No windows to share. Open the window you want first.'
      grid.append(p)
      return
    }
    for (const s of list) {
      const b = document.createElement('button')
      b.className = 'source' + (chosen === s.id ? ' on' : '')
      b.title = s.name
      const frame = document.createElement('span')
      frame.className = 'thumb'
      if (s.thumb) { const img = document.createElement('img'); img.src = s.thumb; img.alt = ''; frame.append(img) }
      const label = document.createElement('span')
      label.className = 'label'
      if (s.icon) { const ic = document.createElement('img'); ic.src = s.icon; ic.alt = ''; ic.className = 'icon'; label.append(ic) }
      const name = document.createElement('span')
      name.textContent = s.kind === 'screen' && list.length === 1 ? 'Your screen' : s.name
      label.append(name)
      b.append(frame, label)
      b.addEventListener('click', () => { chosen = s.id; $('#share').disabled = false; render() })
      b.addEventListener('dblclick', () => window.picker.choose(s.id))
      grid.append(b)
    }
  }

  document.querySelectorAll('.tab').forEach(t => t.addEventListener('click', () => {
    kind = t.dataset.kind
    document.querySelectorAll('.tab').forEach(x => { x.classList.toggle('active', x === t); x.setAttribute('aria-selected', String(x === t)) })
    $('#hint').textContent = kind === 'screen'
      ? "Your computer's sound is included when you share a whole screen."
      : 'Only this window is recorded; anything on top of it is not.'
    render()
  }))
  $('#cancel').addEventListener('click', () => window.picker.choose(null))
  $('#share').addEventListener('click', () => chosen && window.picker.choose(chosen))
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape') window.picker.choose(null)
    if (e.key === 'Enter' && chosen) window.picker.choose(chosen)
  })

  const res = await window.picker.sources()
  sources = res.sources || []
  $('#who').textContent = `${res.appTitle} wants to record or capture your screen. Pick what it can see.`
  const screens = sources.filter(s => s.kind === 'screen')
  if (screens.length === 1) { chosen = screens[0].id; $('#share').disabled = false }
  render()
})()
