// The tray (Windows notification area / macOS menu bar) icon and its menu.
//
// Closing the window while apps are running (or phone access is on) leaves the
// launcher here instead of quitting, so the apps keep running. The menu shows
// what's running with Open / Restart / Close, pinned apps with Open, and the
// way back to the window. Quitting from here closes every app.
const { Tray, Menu } = require('electron')

const live = a => a.backend !== 'stopped' || a.frontend !== 'stopped'
const ready = a => a.backend === 'running' && a.frontend === 'running'

class LauncherTray {
  /**
   * actions: { show(), open(slug, where), start(slug), restart(slug), stop(slug), stopAll(), quit() }
   * getApps: () => app views (see appView in main.js)
   */
  constructor({ actions, getApps, alwaysOn = () => false }) {
    this.actions = actions
    this.getApps = getApps
    this.alwaysOn = alwaysOn // apps kept ready: "close" restarts them
    this.tray = null
    this.image = null
    this.timer = null
  }

  /** Called with the launcher's icon (a nativeImage) once it's known. */
  setImage(image) {
    if (!image || image.isEmpty()) return
    this.image = image.resize({ width: 32, height: 32, quality: 'best' })
    if (!this.tray) {
      this.tray = new Tray(this.image)
      this.tray.on('click', () => this.actions.show())
      this.tray.on('double-click', () => this.actions.show())
    } else {
      this.tray.setImage(this.image)
    }
    this.refresh()
  }

  /** Rebuild the menu soon; app state changes come in bursts. */
  update() {
    clearTimeout(this.timer)
    this.timer = setTimeout(() => this.refresh(), 250)
  }

  refresh() {
    if (!this.tray || this.tray.isDestroyed()) return
    const apps = this.getApps()
    const running = apps.filter(live)
    const pinned = apps.filter(a => a.pinned && !live(a) && a.exists && a.ready)
    const a = this.actions
    const template = [{ label: 'Show Atrium', click: () => a.show() }, { type: 'separator' }]

    if (running.length) {
      template.push({ label: `Running (${running.length})`, enabled: false })
      for (const app of running) {
        template.push({
          label: ready(app) ? app.title : `${app.title} — starting…`,
          submenu: [
            { label: 'Open', click: () => a.open(app.slug, 'window') },
            { label: 'Open in browser', enabled: ready(app), click: () => a.open(app.slug, 'browser') },
            { type: 'separator' },
            { label: 'Restart', click: () => a.restart(app.slug) },
            { label: this.alwaysOn() ? 'Close and start fresh' : 'Close app', click: () => a.stop(app.slug) },
          ],
        })
      }
      template.push({ type: 'separator' })
    }
    if (pinned.length) {
      template.push({ label: 'Pinned', enabled: false })
      for (const app of pinned) template.push({ label: `Open ${app.title}`, click: () => a.start(app.slug) })
      template.push({ type: 'separator' })
    }
    template.push(
      { label: this.alwaysOn() ? 'Restart all apps' : 'Close all apps', enabled: running.length > 0, click: () => a.stopAll() },
      { label: 'Quit (closes every app)', click: () => a.quit() },
    )
    this.tray.setContextMenu(Menu.buildFromTemplate(template))
    this.tray.setToolTip(running.length ? `Atrium — ${running.length} running` : 'Atrium')
  }

  destroy() {
    clearTimeout(this.timer)
    if (this.tray && !this.tray.isDestroyed()) this.tray.destroy()
    this.tray = null
  }
}

module.exports = { LauncherTray }
