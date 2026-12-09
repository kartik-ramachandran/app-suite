# Atrium

Atrium is the App Launcher's display name (window, tray, sidebar). Its data
stays in `%APPDATA%/App Launcher/`, so the rename kept every setting and app database.

A desktop app (Electron) that holds every app in the suite: it opens them in
one window, keeps them ready, and gives them AI from whichever service you
choose — **Claude** (the Claude Code you're signed in to, or an API key),
**OpenAI**, **Azure OpenAI**, or a free model on your own computer through
**Ollama**. It also works from your phone on the same Wi-Fi.

```bash
cd launcher
npm install
npm start
```

## What it does

**Apps tab** — all 29 apps, read live from `tools/standalone/manifest.json`
plus the three hand-built apps and PDF Services. It is written for people who aren't
developers: no ports, no "backend/frontend", one button.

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
  its folder and taken over, never skipped. Turn warm-up off and Close really
  closes.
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
  there is one — ".NET isn't installed → Download .NET 8", "needs the internet
  the first time", and so on (`PROBLEMS` in `main.js`) — and a **Try again**.
- A running app shows **Running** and a power button to close it.
- The **⋯ menu** has the rest: Open in my web browser, Restart, Close app,
  Pin to the top, and **Troubleshooting details**
  (the raw output, with *Copy details* to send to whoever helps).
- **Setup banners** at the top say, once, what's missing before anything can
  work: .NET 8 or Node.js not installed (with download links and *Check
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
  Claude, Azure OpenAI or OpenAI key, or Ollama. Keys are stored on this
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

Settings → **Turn on phone access** shows a pairing code and a link. Open the
link on a phone on the same Wi-Fi; the same launcher appears, sized for the
phone.

Guardrails (all in `remote.js`):

- Every request needs the pairing token. The link swaps it for an
  HttpOnly cookie. Turning phone access off and on again makes a new token,
  so old links and paired phones stop working.
- Only devices on your own network (private IP ranges) are served; anything
  else gets 403, so a router port-forward can't expose it.
- Settings and phone access can only be changed on the computer.
- **Apps open on the phone too.** While phone access is on, each running
  app gets its own address on your network (its port + 1000, `AppProxies`
  in `remote.js`) that forwards to the app on this computer, live reload and
  WebSockets included. Each one needs the same pairing cookie (401
  otherwise) and passes the same private-network check, and turning phone access
  off closes them all. The apps themselves still listen on localhost only.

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

- Node.js 20+, the .NET 10 SDK and the .NET 8 runtime (to run the apps)
- Optional: Claude Code installed and signed in, so the apps can use Claude
  with no key ("Claude on this computer"). Atrium finds it on your PATH.

## Design

The UI is built on the suite's own design tokens, shared with every app: a
navy sidebar (pages, plus the apps open inside Atrium), a white page header
with the page's actions, bordered white cards on a neutral page, teal primary
buttons, underline tabs, and Open Sans. The tokens live in `renderer/tokens/`
(see its README), and `renderer/styles.css` maps them onto Atrium. Below 1100px wide the sidebar
becomes an icon rail; on a phone it turns into a top bar.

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

`electron-builder.config.js` packs Atrium and the source of every app it lists
(no `node_modules`, build output, databases or key files) into a per-user,
one-click Windows installer. Installed, Atrium finds the apps in its
`resources/suite` folder and sets each one up on first run, exactly as from
source. The icon is `renderer/assets/atrium.ico`.

## Files

| File | What it is |
|---|---|
| `main.js` | Electron main process; one API for the window and the phone; app windows, notifications |
| `apps.js` | Builds the app list from the repo; Bootstrap → Phosphor icon names |
| `processes.js` | Starts and stops apps; kills the whole process tree so ports are freed |
| `local-claude.js` | Serves the Anthropic Messages API on 127.0.0.1, answered by the local `claude` CLI (no tools, safe mode) |
| `electron-builder.config.js` | The Windows installer: what it carries and how it installs |
| `warmup.js` | Gets every app ready in the background when the launcher opens, within the computer's memory |
| `remote.js` | Phone access server |
| `tray.js` | Tray icon and menu |
| `preload.js` | The window's only bridge to Node (context isolation on, Node off) |
| `scripts/vendor-icons.js` | Copies the Phosphor font into `renderer/vendor` |
| `renderer/` | The UI; the same page runs on the desktop and the phone |
