// Secrets at rest: AI keys, MCP server credentials, the per-app JWT signing
// keys and the phone-access TLS key are encrypted with Electron's safeStorage
// (DPAPI on Windows, Keychain on macOS, libsecret/kwallet on Linux) before they
// touch the disk. A file mode of 0o600 does nothing on Windows, so this is
// what actually keeps another account or a copied settings file from reading them.
//
// Stored form: "enc:v1:<base64>". A plain string is a value from before
// encryption (or from a computer with no keyring); it is read as-is and
// rewritten encrypted on the next save (see migrate in main.js).
const fs = require('fs')
const path = require('path')
const crypto = require('crypto')

const PREFIX = 'enc:v1:'
let safeStorage = null
try { safeStorage = require('electron').safeStorage } catch { /* plain node (tests, scripts) */ }

function available() {
  try { return !!safeStorage && safeStorage.isEncryptionAvailable() } catch { return false }
}

/** Encrypt a string for storage. Empty stays empty. Without a keyring the value is stored as-is (and warned about once). */
let warned = false
function seal(value) {
  const s = value == null ? '' : String(value)
  if (!s || s.startsWith(PREFIX)) return s
  if (!available()) {
    if (!warned) { warned = true; console.warn('[atrium] safeStorage is not available on this computer: secrets are stored unencrypted.') }
    return s
  }
  return PREFIX + safeStorage.encryptString(s).toString('base64')
}

/** Decrypt a stored value. Returns '' for a value that can't be decrypted (another user's or another computer's). */
function open(stored) {
  const s = stored == null ? '' : String(stored)
  if (!s.startsWith(PREFIX)) return s
  if (!available()) return ''
  try { return safeStorage.decryptString(Buffer.from(s.slice(PREFIX.length), 'base64')) } catch { return '' }
}

/** True when the value is stored in plaintext but could be encrypted. */
const needsSealing = stored => !!stored && typeof stored === 'string' && !stored.startsWith(PREFIX) && available()

/**
 * A small JSON file of named secrets (per-app JWT keys, the TLS private key).
 * Values are sealed individually; the file is rewritten atomically.
 */
class SecretFile {
  constructor(file) {
    this.file = file
    this.data = {}
    try { this.data = JSON.parse(fs.readFileSync(file, 'utf8')) || {} } catch { this.data = {} }
    // Migrate anything stored before encryption was available.
    if (Object.values(this.data).some(needsSealing)) this.save()
  }
  get(name) { return this.data[name] == null ? null : open(this.data[name]) || null }
  set(name, value) { this.data[name] = seal(value); this.save() }
  delete(name) { delete this.data[name]; this.save() }
  /** The value, made (random, 48 bytes, base64) and stored on first use. */
  getOrCreate(name, make = () => crypto.randomBytes(48).toString('base64')) {
    const v = this.get(name)
    if (v) return v
    const fresh = make()
    this.set(name, fresh)
    return fresh
  }
  save() {
    fs.mkdirSync(path.dirname(this.file), { recursive: true })
    const tmp = `${this.file}.tmp`
    fs.writeFileSync(tmp, JSON.stringify(this.data, null, 2), { mode: 0o600 })
    fs.renameSync(tmp, this.file)
  }
}

module.exports = { seal, open, needsSealing, available, SecretFile, PREFIX }
