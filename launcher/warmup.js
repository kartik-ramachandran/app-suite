// Warm-up: get every app ready in the background as soon as the launcher opens,
// so pressing Open shows the app at once instead of after a wait.
//
// • Apps are taken in order: pinned, then the ones used most recently, then the
//   rest. A few at a time (starting an app is mostly building it, which is
//   heavy), more on a computer with more cores.
// • Each app is started only while the computer has memory to spare for it.
//   Once memory runs short, the remaining apps are only *prepared* — their
//   one-time setup (packages, first build) is done but nothing runs — so
//   opening them later still skips the slow part.
// • Never in the way: an app the person starts, closes or is already using is
//   left alone; "Close all" stops the warm-up for this session; an app whose
//   ports another program holds is skipped, never taken over.
const os = require('os')

const GB = 1024 ** 3
const PER_APP = 0.6 * GB   // roughly what one app (service + screens) uses
const RESERVE = 2 * GB     // always leave this much free for everything else

class WarmUp {
  /**
   * @param {object} o
   * @param {() => object[]} o.getApps        the app list
   * @param {(slug: string) => string} o.stateOf  stopped | starting | running | failed
   * @param {(app: object) => Promise} o.start    start quietly, without taking ports
   * @param {(app: object) => Promise} o.prepare  one-time setup only
   * @param {() => void} o.onChange
   */
  constructor({ getApps, stateOf, start, prepare, onChange }) {
    Object.assign(this, { getApps, stateOf, start, prepare, onChange })
    this.concurrency = Math.max(1, Math.min(3, Math.floor(os.cpus().length / 4)))
    this.reset()
  }

  reset() {
    this.active = false
    this.queue = []               // slugs still to do
    this.inFlight = new Map()     // slug -> 'launching' (setting up) | 'start' (booting) | 'prepare'
    this.done = new Set()         // slugs handled this session
    this.skipped = new Set()      // ports taken by another program
    this.preparedOnly = new Set() // set up, but not started (memory)
    this.lowMemory = false
  }

  /** Begin (or resume) warming. `order` is the priority list of slugs. */
  run(order) {
    const apps = this.getApps().filter(a => a.published || (a.backend && a.frontend))
    const known = new Set(apps.map(a => a.slug))
    const rest = apps.map(a => a.slug).filter(s => !order.includes(s))
    this.queue = [...order.filter(s => known.has(s)), ...rest]
      .filter(s => !this.done.has(s) && !this.inFlight.has(s))
    this.total = known.size
    this.lowMemory = false
    this.active = true
    this.pump()
  }

  /** Stop warming for this session; whatever already runs keeps running. */
  cancel() {
    this.queue = []
    this.active = false
    this.onChange()
  }

  /** The person took over this app (opened, closed or restarted it). */
  forget(slug) {
    this.queue = this.queue.filter(s => s !== slug)
    this.done.add(slug)
  }

  isWarming(slug) { return this.inFlight.has(slug) }
  isQueued(slug) { return this.active && this.queue.includes(slug) }

  hasRoom() {
    const starting = [...this.inFlight.values()].filter(k => k !== 'prepare').length
    return os.freemem() > RESERVE + PER_APP * (starting + 1)
  }

  /** Called whenever app states change: frees finished slots, fills empty ones. */
  pump() {
    // prepare()/start() report changes synchronously, which lands back here.
    if (this.pumping) return
    this.pumping = true
    try { this.fill() } finally { this.pumping = false }
    this.onChange()
  }

  fill() {
    for (const [slug, kind] of this.inFlight) {
      if (kind === 'start' && this.stateOf(slug) !== 'starting') { this.inFlight.delete(slug); this.done.add(slug) }
    }
    while (this.active && this.inFlight.size < this.concurrency && this.queue.length) {
      const slug = this.queue.shift()
      const app = this.getApps().find(a => a.slug === slug)
      if (!app || this.stateOf(slug) !== 'stopped') { this.done.add(slug); continue }
      if (!this.lowMemory && !this.hasRoom()) this.lowMemory = true
      if (this.lowMemory) {
        this.inFlight.set(slug, 'prepare')
        this.prepare(app)
          .then(() => this.preparedOnly.add(slug), () => {})
          .finally(() => { this.inFlight.delete(slug); this.done.add(slug); this.pump() })
      } else {
        // 'launching' until its processes exist; then 'start' until it answers.
        this.inFlight.set(slug, 'launching')
        this.start(app).then(
          () => { if (this.inFlight.get(slug) === 'launching') this.inFlight.set(slug, 'start') },
          err => {
            if (err?.code === 'PORT_BUSY') this.skipped.add(slug)
            this.inFlight.delete(slug); this.done.add(slug)
          }).finally(() => this.pump())
      }
    }
    if (this.active && !this.queue.length && !this.inFlight.size) this.active = false
  }

  status() {
    const apps = this.getApps().filter(a => a.published || (a.backend && a.frontend))
    const ready = apps.filter(a => this.stateOf(a.slug) === 'running').length
    return {
      active: this.active,
      total: apps.length,
      ready,
      left: this.queue.length + this.inFlight.size,
      preparedOnly: this.preparedOnly.size,
      lowMemory: this.lowMemory,
    }
  }
}

module.exports = { WarmUp }
