// Local CDP inspection for the running Atrium development window.
const fs = require('fs')
const path = require('path')
async function main() {
  const targets = await fetch('http://127.0.0.1:9229/json/list').then(r => r.json())
  const target = targets.find(t => t.url.includes('/launcher/renderer/index.html'))
  if (!target) throw new Error('Atrium debugging window not found')
  const socket = new WebSocket(target.webSocketDebuggerUrl)
  await new Promise((resolve, reject) => { socket.onopen = resolve; socket.onerror = reject })
  let id = 0
  const pending = new Map()
  socket.onmessage = e => {
    const message = JSON.parse(e.data)
    if (pending.has(message.id)) {
      const { resolve, reject } = pending.get(message.id)
      pending.delete(message.id)
      if (message.error) reject(new Error(message.error.message)); else resolve(message.result)
    }
  }
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    pending.set(++id, { resolve, reject }); socket.send(JSON.stringify({ id, method, params }))
  })
  const evaluate = async expression => {
    const result = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.text + ': ' + result.exceptionDetails.exception?.description)
    return result.result.value
  }
  try {
    const viewport = process.argv.find(a => a.startsWith('--viewport='))?.slice(11)
    if (viewport) {
      const [width, height] = viewport.split('x').map(Number)
      await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false })
    }
    if (process.argv.includes('--reload')) {
      await send('Page.reload', { ignoreCache: true })
      await new Promise(r => setTimeout(r, 1500))
    }
    const expression = process.argv.find(a => a.startsWith('--eval='))?.slice(7)
    if (expression) console.log(JSON.stringify(await evaluate(expression), null, 2))
    if (process.argv.includes('--keyboard-check')) {
      const original = await evaluate('document.querySelector("input[name=aiProvider]:checked").value')
      await evaluate('document.querySelector(".nav-item[data-tab=settings]").click(); document.querySelector("[data-section=aiCard].chip").click()')
      await new Promise(r => setTimeout(r, 500))
      await evaluate('document.querySelector("input[name=aiProvider][value=ClaudeLocal]").click(); document.querySelector("input[name=aiProvider][value=ClaudeLocal]").focus()')
      await send('Input.dispatchKeyEvent', { type: 'keyDown', key: 'ArrowRight', code: 'ArrowRight', windowsVirtualKeyCode: 39 })
      await send('Input.dispatchKeyEvent', { type: 'keyUp', key: 'ArrowRight', code: 'ArrowRight', windowsVirtualKeyCode: 39 })
      const selected = await evaluate('document.querySelector("input[name=aiProvider]:checked").value')
      await evaluate(`document.querySelector('input[name=aiProvider][value="${original}"]').click()`)
      if (selected !== 'Claude') throw new Error('Radio arrow-key navigation failed')
      console.log('PASS: native radio keyboard navigation')
    }
    const screenshot = process.argv.find(a => a.startsWith('--screenshot='))?.slice(13)
    if (screenshot) {
      await new Promise(r => setTimeout(r, 500))
      const result = await send('Page.captureScreenshot', { format: 'png' })
      const destination = path.resolve(screenshot)
      fs.mkdirSync(path.dirname(destination), { recursive: true })
      fs.writeFileSync(destination, Buffer.from(result.data, 'base64'))
      console.log(destination)
    }
  } finally { await send('Emulation.clearDeviceMetricsOverride'); socket.close() }
}
main().catch(e => { console.error(e); process.exitCode = 1 })
