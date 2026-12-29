# Atrium

Atrium is the App Launcher's display name (window, tray, sidebar). Its data
stays in `%APPDATA%/App Launcher/`, so the rename kept every setting and app database.

A desktop app (Electron) that holds every app in the suite: it opens them in
one window, keeps them ready, and gives them AI from whichever service you
choose — **Claude** (the Claude Code you're signed in to, or an API key),
**OpenAI**, **Azure OpenAI**, or a free model on your own computer through
**Ollama**. It also works from your phone on the same Wi-Fi.

People who use Atrium install it: **Atrium-Setup-<version>.exe** from the
repository's Releases. It carries every app ready-built and the .NET runtime
they run on, so there is nothing else to install and nothing developer-facing
in it. To work on Atrium itself:

```bash
cd launcher
npm install
npm start
```

## What it does

**Apps tab** — 42 tiles: the generated apps in `tools/standalone/manifest.json`
plus the hand-built ones listed in `apps.js` (`HAND_BUILT`); Cosmos is built into
Atrium itself. It is written for people who aren't developers: no ports, no
"backend/frontend", no "dev mode", one button.

- **Warm-up: apps are ready before anyone asks.** When the launcher opens it
  gets every app ready in the background (`warmup.js`) — pinned apps first,
  then the most recently used, a few at a time. A line above the apps shows
  *Getting your apps ready — 12 of 28 ready*; any app can be opened meanwhile
  and comes up as soon as it's ready. Apps start only while the computer has
  memory to spare (about 0.6 GB each, keeping 2 GB free); past that, the rest
  are only *set up* (packages installed, first build done) so they still open
  in seconds. Warm-up never takes a port from another program, stays quiet (no
  notifications), and stops for the session on **Close all** or **Not now**.
  On this repo's dev machine the first-ever warm-up of all 28 took about 3¼
  minutes, a later one about 1¼, and Open on a warm app is instant. Turn it
  off in Settings → *This computer*. The same card can open the launcher at
  sign-in (to the tray) so the apps are waiting before anyone thinks of them.
- **Apps open inside the launcher.** Open turns the launcher into that app,
  under a slim bar: **All apps** to go back, a tab per opened app (× closes
  the tab; the app stays warm), and buttons for reload, *open in my web
  browser* and *open in its own window*. While an app is still getting ready
  its tab shows a plain "getting it ready" screen and the app replaces it by
  itself. The app runs in a sandboxed `WebContentsView` with the same origin
  lock and permissions an app window has.
- **Claude on this computer — no key needed** (`local-claude.js`). If Claude
  Code is installed and signed in here, the launcher finds it and every app
  uses it: the launcher serves the Anthropic Messages API on 127.0.0.1 (with a
  per-session key) and points each app's `Anthropic__BaseUrl` at it, so no app
  changes. Each request runs `claude -p` with **no tools**, customisations off
  (`--safe-mode`), no saved session, in an empty folder; images and PDFs pass
  through as attachments, function tools are described in the prompt and the
  reply's `<tool_call>` blocks come back as `tool_use`, and streaming is
  served as Messages-API events. It's the choice whenever Claude is picked and
  no Claude key is set; Settings shows whether it was found, with **Check
  again** after installing or signing in.
- **Apps stay ready.** While warm-up is on, every app is kept running: **Close**
  (the ↻ button, the tray, or **Restart all**) closes the app's tab or window and
  starts it again fresh, and an app that crashes is restarted by itself (up to 3
  times in 10 minutes; after that its card shows the problem and **Try again**).
  A leftover copy of an app (from a crash or a killed launcher) is recognised by
  its command line lying in the app's own folder (or its release build) and
  taken over. **Any other program on an app's port is never stopped by itself**:
  the card says "<program> is using what this app needs to start", with a
  **Stop <program>** button — on the computer only, after a confirmation.
  Turn warm-up off and Close really closes.
- **Stopping only touches what Atrium started.** Stop/Close kill the process
  tree of the PID Atrium spawned (`taskkill /T` on Windows; on macOS/Linux each
  app is its own process group and the group is signalled). Quitting Atrium
  stops every app, with a synchronous last pass on exit; the PIDs it started
  are remembered in `running.json`, so leftovers from an Atrium that crashed
  are stopped on the next launch (only if their command line is still in that
  app's folder — a reused PID is never touched).
- **Ready-built apps.** An app with a release build (see *Production mode*
  below) runs as ONE process (`dotnet <App>.dll`, Production, serving its
  screens from `wwwroot`). Installed, every app has one and runs on Atrium's
  own .NET runtime (`resources/dotnet`); there is no dev mode, and an app
  missing from the install says "Reinstall Atrium" instead. Only a source run
  (`npm start`) falls back to `dotnet run` + Vite for an app without a build;
  the cards never say which.
- **New AI keys reach running apps by themselves**: saving AI settings restarts
  only each running app's service, in the background; open app windows stay.
- **Open** does everything. If the app isn't running it starts it (installing
  its packages the first time), shows plain progress — *Setting up for the
  first time…*, *Starting…*, *Almost ready…* — and the app's window opens by
  itself when it's ready. If it's already running, the window comes up at once.
- The app opens in its own launcher window (sandboxed, no access to Node;
  links to other sites go to your browser; camera and microphone allowed for
  the apps' own localhost addresses only). Apps started here run in **local
  mode**: no sign-in, and they only answer on this computer (enforced in each
  app's `Middleware/LocalMode.cs`).
- If an app **can't start**, the card says why in plain words, with a fix where
  there is one — ".NET isn't installed → Download .NET 10", "needs the internet
  the first time", and so on (`PROBLEMS` in `main.js`) — and a **Try again**.
- A running app shows **Running** and a power button to close it.
- The **⋯ menu** has the rest: Open in my web browser, Restart, Close app,
  Pin to the top, and **Troubleshooting details**
  (the raw output, with *Copy details* to send to whoever helps).
- **Setup banners** at the top say, once, what's missing before anything can
  work: .NET 10 or Node.js not installed (with download links and *Check
  again*), or no AI service set up yet (*Set up AI* → Settings).
- Filter by **All / Open now / Pinned**. `Ctrl+K` (or `/`) searches; `Enter`
  on a single match opens it. `Ctrl+1/2/3` switch tabs.
- Each app keeps its own database under the launcher's data folder
  (`%APPDATA%/App Launcher/app-data/<app>/app.db`), separate from any
  database you made by hand.

**Let's get you started** (`renderer/setup-flow.js`) — opens by itself the
first time, unless AI is already set up. Four short steps, each with
**Set up later**:

1. **Choose how to connect**, in plain words: use the Claude Code you're
   already signed in to, connect an AI service with a key (Claude, OpenAI,
   Azure OpenAI), or run a free model on this computer with Ollama. Each
   choice says what it needs and what it may cost; what's already installed
   is detected and marked.
2. **Follow the steps** for that choice only — links, an example of what a
   key looks like, and *Where do I find this?*.
3. **Test the connection** (`ai-test.js`): one tiny real request. Settings
   are saved only when it works; a failure is explained in everyday words
   (key not accepted, no credit left, model not found, offline, Ollama not
   running) with the next thing to do.
4. **Open a first app** with a suggested task — Signature Studio, PDF
   Services or Kitchen — so the first result comes within a minute.

**Setup & help** in the sidebar (and *Run guided setup* in Settings → AI)
opens it again at any time. Advanced options stay in Settings, which sits at
the bottom of the sidebar.

**Tray** — closing the window while apps are running (or phone access is on)
leaves the launcher in the tray instead of stopping everything. The tray menu
lists open apps (Open, Open in browser, Restart, Close app), pinned apps
(Open), Close all apps, and Quit, which closes every app. Starting the launcher a second time
brings the open one forward. When an app you started becomes ready or fails,
you get a notification (only while the launcher isn't the window in front).
Both are switches under Settings → This computer.

**Settings** — one section at a time, as tabs (the last one opened is remembered):

- **AI:** which service the apps use — Claude on this computer (no key), a
  Claude, Azure OpenAI or OpenAI key, or Ollama. With a Claude key, *Model* is
  a dropdown of the current Claude models (Opus 5.6 recommended, Sonnet 5.6,
  Haiku 5.5, Fable 5.2); the default, *Let each app choose*, leaves each app
  on its own model (Claude Sonnet 5.5). A model saved earlier that isn't in the
  list still shows. Keys are stored on this
  computer only (Atrium's data folder, never the repo) and passed to each app
  as environment variables when it starts. The window never reads a saved key
  back; it only shows whether one is set.
- **Your data:** where everything is kept. Each app has its own folder in the
  data folder (`%APPDATA%/App Launcher/app-data/<app>/` by default) holding its
  local SQLite database (`app.db`) and the files it saves — uploads, videos,
  keys (Atrium passes the folder as `APP_DATA_DIR`). Shows the size per app,
  opens any folder, **moves** the whole data folder elsewhere (apps are closed,
  copied over, and started again), and **clears** one app's data or
  everything, after a confirmation. Settings and AI keys are never cleared.
  Below that, **files you save from the apps** (converted PDFs, card PNGs,
  exports) go to `Downloads/Atrium` — or a folder you choose, or ask each time
  — with a notification that shows the file.
- **Integrations:** MCP servers — see *Integrations (MCP)* below.
- **This computer:** get every app ready on start, open at sign-in, keep apps
  running in the tray when the window closes, notifications.
- **Phone:** see below.

## Using it from your phone

Phone access is **off by default** (every launch) and only the computer can
turn it on: Settings → Phone → pick the network (if this computer has more
than one) → **Turn on phone access**. All of it is enforced in `remote.js`:

- **One address, HTTPS.** Atrium listens on the chosen LAN address only (never
  `0.0.0.0`), over HTTPS. The certificate is self-signed, made on first use
  (and again if the address changes) and kept in Atrium's data folder with its
  private key encrypted (safeStorage). The phone will warn that it doesn't
  know the certificate: Settings → Phone shows its **SHA-256 fingerprint** —
  check it in the browser's certificate details before you accept.
- **Pairing.** The computer shows a one-time **pairing code** (8 characters,
  valid 10 minutes, works once; *New code* makes another). On the phone, open
  the address shown (the copied link fills the code in from the URL fragment,
  which never reaches the server) and enter the code. The phone gets a random
  session token in an `HttpOnly; Secure; SameSite=Strict` cookie that expires
  after 30 days; only its SHA-256 is stored (`phone-devices.json`). Settings →
  Phone lists paired devices — revoke any of them there; a phone can unpair
  itself.
- **Rate limits.** 5 wrong codes from one address in 10 minutes → 429 for that
  address; 20 wrong codes in total → the code is withdrawn.
- **Guards.** Only private-network clients are served (a router port-forward
  can't expose it); the `Host` header must be the chosen address (no DNS
  rebinding); `/rpc` and `/pair` accept only same-origin JSON.
- **What a phone can do.** See apps and their state, start an app that isn't
  running, read logs. It can't stop, restart or close anything, free a port,
  change settings or integrations, or see keys or the pairing code.
- **Apps open on the phone too.** Each app gets its own HTTPS port on the
  chosen address (its screens' port + 1000, `AppProxies`) that forwards a
  paired phone's requests to the app on `localhost`: `Host`/`Origin`/`Referer`
  are rewritten to the app's local address (after checking the phone's
  `Origin` is that same app port), the pairing cookie, `Sec-Fetch-*` and any
  `X-Forwarded-*`/`Forwarded`/`X-Real-IP` headers are removed (the apps'
  local-mode guard refuses forwarded requests, and the proxy never adds them),
  and `X-Local-Session: 1` — which the app requires on `POST
  /api/auth/local-session` — is added by the proxy itself, only on that call.
  The apps themselves still listen on localhost only.

## Production mode (release builds)

```bash
npm run build-apps                      # every app, into launcher/apps-dist/<app>
npm run build-apps -- plant-doctor      # just one
node scripts/build-apps.mjs --out D:\atrium-apps --install
```

For each app: `npm ci` (or `npm install` without a lockfile) when
`node_modules` is missing, `npm run build`, `dotnet publish -c Release`, the
built screens copied into the publish output's `wwwroot`, user config/data
(`appsettings.json`, `appsettings.*.json` except `.example`, `*.db`) removed,
and `atrium-build.json` written; the folder is swapped in only when all of it
worked. Atrium (`apps.js`) uses a build when `atrium-build.json`, the dll and
`wwwroot/index.html` are all there — set `ATRIUM_APPS_DIST` to use another
folder — and otherwise, run from source, falls back to dev mode. An app whose
service doesn't serve its screens (`MapFallbackToFile` missing from
`Program.cs`) is skipped; today all 43 do. Stop an
app in Atrium before rebuilding it. The installer needs a build of every app
(see *Build the installer*).

Every app's service gets a **persistent JWT signing key** (`Jwt__Key`, one per
app, random, encrypted in `secrets.json`), so an app's sign-in survives its
service restarting; dev-mode services also get `LocalMode__AllowedOrigins`
set to their Vite origin.

## Secrets at rest

AI keys, MCP server environment/header values and the MCP expose key in
`settings.json`, plus the per-app JWT keys and the phone certificate's key in
`secrets.json`, are encrypted with Electron `safeStorage` (DPAPI on Windows,
Keychain on macOS, libsecret on Linux) as `enc:v1:…`. Plaintext values from
older versions are encrypted on first load. On a Linux machine with no
keyring, safeStorage is unavailable and values stay plaintext (a warning is
logged).
## Integrations (MCP)

Settings → **Integrations** works both ways (`mcp.js`).

**Use other tools in the apps.** *Add a server* takes either a command
(`npx -y some-mcp-server`, with environment variables such as keys) or an
address (`https://…/mcp`, with headers; the older SSE kind is tried when the
newer one isn't answered). *Test* connects and lists its tools. Each server
can be given to every app or to chosen apps only. Atrium holds the
connections; each app gets one local gateway address and its own token
(`AtriumMcp__Url`, `AtriumMcp__Token`) and sees only the servers it was
given, with tools named `<server>__<tool>`. Saved keys and headers are never
sent back to the window — they show as ••••••.

**Let other AI tools use Atrium.** One switch serves Atrium itself as an MCP
server at `http://127.0.0.1:5398/mcp` (this computer only), protected by a
key shown in the card. Its tools:

- `list_apps`, `open_app`, `start_app`, `restart_app`
- PDF Services: `pdf_info`, `pdf_convert`, `pdf_create`, `pdf_edit`,
  `pdf_text` (with OCR), `pdf_compare` — they work on files in the
  saved-files folder (`Downloads/Atrium` by default), by name.
- Optionally, the tools of the servers connected above.

To add it to Claude Code, the card gives the command:

```bash
claude mcp add --transport http atrium http://127.0.0.1:5398/mcp --header "Authorization: Bearer <key>"
```

A request without the key gets 401. Turning the switch off stops the server;
*New key* makes the old one stop working.

## Requirements

- Installed: nothing. The installer brings the apps and their runtime.
- To work on Atrium: Node.js 20+ and the .NET 10 SDK (every app targets net10.0).
- Optional: Claude Code installed and signed in, so the apps can use Claude
  with no key ("Claude on this computer"). Atrium finds it on your PATH.

## Design

Atrium looks like Buddy (the meeting notetaker): a night-green sidebar with the
current page as a lime pill; a living deep-green **stage** behind the top of
each page (drifting light and a ribbon of fine lines, drawn by a small WebGL
shader in `renderer/backdrop.js`), with big Bricolage type on it; white cards
with large rounded corners that rise over the stage's edge; lime for what
matters (an app that's ready has a lime **Open**, switches and ticks are lime
on ink); Figtree for text. The header floats on the stage and turns to dark
glass once the page scrolls.

**Dropdowns** look the same in Atrium and in every app: a soft field with a
chevron, and an open list that is a rounded card with a tick on the chosen
item. The style lives in `tools/standalone/templates/dropdowns.css`;
`python tools/standalone/apply_dropdowns.py` copies it into every app, and
generated apps get it from their theme.

**The mascot** — Buddy's cousin, drawn from scratch by a shader in the same
file: a ceramic head with a glass face, square-ish eyes (like the window in
Atrium's mark) and an antenna with a lime light where Buddy wears headphones.
It sits on the stage of the Apps and Settings pages, follows the pointer (or
what you're typing in), blinks, and smiles when clicked. While Atrium gets the
apps ready its mouth shows moving bars; once every app is ready it stays
happy.

Both drawings pause while an app is open or the window is hidden, slow down
behind other windows, drop detail (and then movement) on a slow computer, and
stand still with reduced motion. Without WebGL the stage is a still gradient
and the mascot is left out. The colours and shapes are in `renderer/look.css`,
which also points the suite tokens (`renderer/tokens/`) at Buddy's palette, so
`renderer/styles.css` (layout) picks them up. The fonts are in
`renderer/fonts/` (SIL Open Font License; licences alongside). Below 1100px
wide the sidebar becomes an icon rail and the mascot shrinks; below 860px it
hides; on a phone the sidebar turns into a top bar.

## Icons

The UI uses [Phosphor](https://phosphoricons.com) (MIT): `<i class="ph ph-name">`,
`ph-bold`, `ph-fill`. `scripts/vendor-icons.js` copies the font from
`@phosphor-icons/web` into `renderer/vendor/phosphor` on `npm install` and
before `npm start` (git-ignored). It has to live in `renderer/`, because the
page's Content-Security-Policy only allows its own files and the phone server
only serves that folder. App icons come from the manifest's Bootstrap Icons
names, mapped to Phosphor in `apps.js`. The launcher's own icon (taskbar and
tray) is drawn from the Phosphor rocket at startup and cached as `icon.png` in
the data folder.

## Build the installer

```bash
npm run dist    # -> dist/Atrium-Setup-<version>.exe
```

`npm run dist` builds every app (`scripts/build-apps.mjs` -> `apps-dist/`),
packs them (`apps-pack.js` -> `apps-pack/`), copies this computer's .NET 10
runtime (`scripts/stage-runtime.mjs` -> `runtime/`), and makes a per-user,
one-click Windows installer with electron-builder
(`electron-builder.config.js`). The build stops if any app has no ready-built
copy or the runtime is missing. No app source ships.

**Stored once.** The 43 built apps are about 2.3 GB, almost all of it the same
.NET libraries and native code in every app, which is more than an installer
can hold. `apps-pack.js` keeps each distinct file once (about 0.25 GB; only
64-bit Windows native files) with a list of files per app. On first run, and
after an update, Atrium rebuilds each app's folder in
`%LOCALAPPDATA%/Atrium/apps/` from it with hard links (a few seconds, almost no
extra space; a copy where links can't be made). An app whose folder is from
another build is redone; one that can't be (a copy still running) keeps its
old folder and is tried again next start. The installer is about 225 MB.

**Trying a build next to your own Atrium.** `--user-data-dir=<folder>` gives
Atrium a separate profile (settings, app data, its own single-instance lock),
and `ATRIUM_APPS_DIST=<folder>` a separate apps folder:

```powershell
$env:ATRIUM_APPS_DIST = "$env:TEMP\atrium-try\apps"
dist\win-unpacked\Atrium.exe --user-data-dir="$env:TEMP\atrium-try\profile"
```

Its apps use the same ports as your own Atrium's, so open apps from one at a
time. Starting it points "open Atrium when I sign in" at that copy; switch it
back in your own Atrium (Settings → This computer) afterwards. The icon is
`renderer/assets/atrium.ico`.

## Files

| File | What it is |
|---|---|
| `main.js` | Electron main process; one API for the window and the phone; app windows, notifications |
| `apps.js` | Builds the app list from the repo (and finds each app's release build); Bootstrap → Phosphor icon names |
| `processes.js` | Starts and stops apps (release build or dev mode); stops only the process trees it started; never kills another program on a port |
| `secrets.js` | safeStorage encryption for secrets at rest (`settings.json`, `secrets.json`) |
| `scripts/build-apps.mjs` | Release builds of the apps into `apps-dist/` (production mode) |
| `apps-pack.js` | Stores the built apps once for the installer, and sets them up from it on first run |
| `scripts/stage-runtime.mjs` | Copies the .NET 10 runtime the installer carries into `runtime/` |
| `test/` | `npm test`: phone pairing/proxy, port-ownership and app-pack tests (plain node) |
| `local-claude.js` | Serves the Anthropic Messages API on 127.0.0.1, answered by the local `claude` CLI (no tools, safe mode) |
| `electron-builder.config.js` | The Windows installer: what it carries and how it installs |
| `warmup.js` | Gets every app ready in the background when the launcher opens, within the computer's memory |
| `remote.js` | Phone access: HTTPS on one LAN address, pairing codes → session cookies, per-app proxies |
| `tray.js` | Tray icon and menu |
| `preload.js` | The window's only bridge to Node (context isolation on, Node off) |
| `scripts/vendor-icons.js` | Copies the Phosphor font into `renderer/vendor` |
| `renderer/` | The UI; the same page runs on the desktop and the phone |
| `renderer/look.css` | The look (Buddy's): palette, stage, cards, pills, switches |
| `renderer/backdrop.js` | The stage behind each page and the mascot, drawn with WebGL |
