# Backup & Restore

An Atrium app that backs up **every** Atrium app's data into one encrypted file, and
restores the apps you choose from it.

| | Port |
|---|---|
| Screens (Vite) | 5313 |
| Service (.NET 10) | 5363 |

## What it does

- **Back up all apps, or some.** Each app's data folder under Atrium's data root
  (`<data root>/<slug>/`): its SQLite databases, copied with SQLite's online backup API
  so they are consistent even while the app runs and writes, and the files it saved.
  `tmp/`, `temp/`, `cache/`, `*.tmp` and the databases' `-wal`/`-shm`/`-journal` files
  are left out. A file another program holds locked is skipped and named in the result.
- **One encrypted file** (`atrium-backup-YYYYMMDD-HHMMSS.atbackup`): the envelope is
  GenPrompt's backup format — versioned header (`ATBACKUP`, format version, KDF id,
  iterations, salt, nonce prefix, chunk size, passphrase check), PBKDF2-SHA256 at
  600,000 iterations, AES-256-GCM in 1 MiB chunks bound to the header, their order and
  the last-chunk flag. A wrong passphrase is told apart from a damaged file. Inside is a
  zip of `apps/<slug>/…` and `manifest.json` (apps, every file's size and SHA-256).
- **Restore in two steps.** Upload (up to 4 GB) or pick a scheduled backup: it is
  decrypted and every file checked against the manifest, paths are checked to stay
  inside `apps/<slug>/`, every database passes `PRAGMA quick_check`. Nothing is replaced
  yet. Then choose the apps, see them named, type `REPLACE`.
- **Running apps are never swapped.** An app counts as running when one of its ports
  answers on this computer or a database in its folder is held open. Stop it in Atrium,
  press *Check again*, then restore. Each replaced folder is kept as a **rollback copy**
  (`<this app's folder>/rollbacks/…`), which can be put back or deleted on the page.
- **Daily backup**, off by default: a folder (outside the data root), an hour, how many
  to keep. Its passphrase is stored encrypted with ASP.NET Data Protection, keys sealed
  with DPAPI to this Windows account.
- **Last backup per app**, history, dark mode, phone layout.

## What is not in a backup

- **Atrium's own settings and AI keys.** Atrium keeps `settings.json` and `secrets.json`
  in its own folder, outside the data root, sealed with Electron `safeStorage` (DPAPI on
  Windows) — so they only work for this Windows account on this computer. After
  restoring onto another computer, enter the AI keys again in Atrium's Settings. The
  apps' sign-in keys are made again by Atrium; local mode signs you in by itself.
- This app's own folder (its schedule, keys, staged restores and rollback copies).
- Ollama models.

## Run it

Atrium starts it with `APP_DATA_DIR=<data root>/backup-restore` and
`ConnectionStrings__DefaultConnection=Data Source=<that folder>/app.db`; the data root
is the parent of `APP_DATA_DIR`. To run it by hand against a data root, set
`Backup__DataRoot`:

```powershell
$env:Backup__DataRoot = 'C:\path\to\data-root'; ./start.ps1 -Local
```

## Security

Every API controller is `[Authorize]`; local mode is loopback-only (`Middleware/LocalMode.cs`).
Error responses carry messages written for people, never exception text. Backups,
restores and scheduled runs have their own rate limit (60 an hour). No external
process is started and no outbound call is made except a TCP connect to the apps'
own loopback ports to see whether they are running.

## Tests

```bash
cd backend && dotnet test          # crypto, schedule, manifest checks, live-database copy, API round trips
cd frontend && npx vitest run && npx tsc -b --noEmit && npx eslint . && npx vite build
```
