// Screen / window picker for apps that record the screen (Signal's recorder,
// screenshots). Chromium in Electron has no picker of its own, so a page's
// getDisplayMedia() lands in setDisplayMediaRequestHandler, which asks here.
//
// The picker is a small modal window with its own preload: it can list the
// sources and return one choice, nothing else. Returns the chosen
// DesktopCapturerSource, or null when the person cancels.
const path = require('path')
const { BrowserWindow, desktopCapturer, ipcMain } = require('electron')

let open = null // one picker at a time; a second request waits for the first

async function listSources() {
  const sources = await desktopCapturer.getSources({
    types: ['screen', 'window'],
    thumbnailSize: { width: 480, height: 270 },
    fetchWindowIcons: true,
  })
  return sources
    .filter(s => s.name && !/^Atrium — choose what to share$/.test(s.name))
    .map(s => ({
      id: s.id,
      name: s.name,
      kind: s.id.startsWith('screen:') ? 'screen' : 'window',
      thumb: s.thumbnail.isEmpty() ? null : s.thumbnail.toDataURL(),
      icon: s.appIcon && !s.appIcon.isEmpty() ? s.appIcon.toDataURL() : null,
      source: s,
    }))
}

function pickSource({ parent, icon, appTitle } = {}) {
  if (open) return open
  open = new Promise(resolve => {
    let sources = []
    let done = false
    const w = new BrowserWindow({
      width: 860, height: 620, minWidth: 560, minHeight: 420,
      title: 'Atrium — choose what to share',
      parent: parent && !parent.isDestroyed() ? parent : undefined,
      modal: !!(parent && !parent.isDestroyed()),
      autoHideMenuBar: true, backgroundColor: '#ffffff', show: false,
      ...(icon ? { icon } : {}),
      webPreferences: { preload: path.join(__dirname, 'picker-preload.js'), contextIsolation: true, nodeIntegration: false, sandbox: true },
    })
    const finish = choice => {
      if (done) return
      done = true
      ipcMain.removeHandler('picker:sources')
      ipcMain.removeAllListeners('picker:choose')
      if (!w.isDestroyed()) w.close()
      resolve(choice)
    }
    ipcMain.handle('picker:sources', async e => {
      if (e.sender !== w.webContents) return []
      sources = await listSources()
      return { appTitle: appTitle || 'An app', sources: sources.map(({ source, ...rest }) => rest) }
    })
    ipcMain.on('picker:choose', (e, id) => {
      if (e.sender !== w.webContents) return
      finish(sources.find(s => s.id === id)?.source || null)
    })
    w.on('closed', () => finish(null))
    w.webContents.on('will-navigate', e => e.preventDefault())
    w.webContents.setWindowOpenHandler(() => ({ action: 'deny' }))
    w.once('ready-to-show', () => w.show())
    w.loadFile(path.join(__dirname, 'renderer', 'picker.html'))
  }).finally(() => { open = null })
  return open
}

module.exports = { pickSource }
