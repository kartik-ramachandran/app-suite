# People

Your contact book across the Atrium apps: everyone from business cards, Life
Manager and your meetings in one place, deduplicated, with a nudge when it's
been a while since you were in touch and a reminder before birthdays.

Ports: screens **5306**, service **5356**.

## What it does

- **People**: name, emails, phones, company, role, tags, birthday (with or
  without the year), "catch up every N days", notes. Search, filter by tag,
  "due to reconnect" and "birthdays soon".
- **Timeline**: conversations you log (met, call, message, email) plus the
  meetings you shared in Meeting Manager, linked to them there.
- **Merge** duplicates: emails, phones and tags are combined, blanks filled,
  notes joined and conversations moved across.
- **Nudges**: a catch-up is due when the interval has passed since the last
  contact (a logged conversation or a past shared meeting); birthdays show for
  the next 14 days. 29 February falls on the 28th in other years.

## Bringing people in

Everything is matched to people already here **by email first, then by name**
(case and spacing ignored), so importing twice adds no one twice.

| From | How | What is read |
|---|---|---|
| Life Manager | **From Life Manager** | `LifeRelationships` (`Name`, `Circle` as a tag, `LastContactedAt`, `Notes`) |
| Meeting Manager | **From meetings** | attendees in `CalendarEvents.AttendeesJson` and `MeetingWorkspaces.AttendeesJson` (`[{Name, Email}]`); your own address and room/robot addresses are skipped; a past meeting moves "last in touch" forward |
| Business cards | **From a card** | Card Scanner reads a card and hands it back without storing it, so there is nothing to import from it. Instead paste vCards (any number, versions 2.1 to 4.0) or scan a photo of a card here and check the fields before saving |

The other apps' databases are opened **read-only** from their sibling data
folders (`Mode=ReadOnly`, `Services/Atrium/SiblingDb.cs`) and never written.
Rows are matched to you by your email in that app's `Users` table. An app that
isn't set up (no database, table or column) gives a short note instead.

Photo scans need an AI provider (vision). The photo is shrunk in the browser,
read in memory and discarded; without AI the page says "AI isn't set up" and
the vCard paste and manual entry still work.

## Shared with Today: `AtriumUpcoming`

People keeps the suite's shared table of dated items in its own database:

| Column | Value |
|---|---|
| `Source` | `people` |
| `ItemId` | `<person id>:reconnect` or `<person id>:birthday` |
| `Title` / `Detail` | "Catch up with Ana" / "last in touch 2026-11-02"; "Ana's birthday" / "turns 40" |
| `Date` | the catch-up's due date, or the next birthday (yyyy-MM-dd) |
| `Route` | `/?id=<person id>` |

The rows are rewritten after every change and hourly
(`Services/UpcomingRefresher.cs`, so passed birthdays move on). The table has
no account column, so it only holds Atrium's owner account's people (local
mode); other accounts' people never go into it.

## Running it

```powershell
./start.ps1 -Local     # service (Development, :5356) + screens (:5306), no sign-in
```

```bash
bash start.sh --local
```

By hand: `cd backend/People.Api; dotnet run` and `cd frontend; npm install; npm run dev`.
Outside Development the service refuses to start without `Jwt__Key`.

## AI providers

Every AI feature runs on **Claude**, **Azure OpenAI**, **OpenAI**, or a **local
model through Ollama** (no API key, nothing leaves your computer). Fill in any one
(or more) in `appsettings.json`, or set them as environment variables:

| Provider | Settings | Environment variables |
|---|---|---|
| Claude | `Anthropic:ApiKey`, `Anthropic:Model` (default `claude-sonnet-5-5`) | `Anthropic__ApiKey`, `Anthropic__Model` |
| Azure OpenAI | `AzureOpenAI:Endpoint`, `AzureOpenAI:ApiKey`, `AzureOpenAI:DeploymentName` | `AzureOpenAI__Endpoint`, `AzureOpenAI__ApiKey`, `AzureOpenAI__DeploymentName` |
| OpenAI | `OpenAI:ApiKey`, `OpenAI:DefaultModel` (default `gpt-4o`) | `OpenAI__ApiKey`, `OpenAI__DefaultModel` |
| Ollama (local) | `Ollama:Enabled` = `true`, `Ollama:BaseUrl` (default `http://localhost:11434`), `Ollama:Model` (default `llama3.2`) | `Ollama__Enabled`, `Ollama__BaseUrl`, `Ollama__Model` |

`AI:PreferredProvider` (`Claude`, `Azure`, `OpenAI` or `Ollama`) picks which one
answers when more than one is configured; otherwise the first configured of
Claude, Azure, OpenAI, Ollama is used. The switch lives in `Services/AiChatClients.cs`;
Claude calls go through `Services/ClaudeChatClient.cs` (Anthropic Messages API,
text + images + PDFs + tools + streaming).

**Running free with Ollama:** install [Ollama](https://ollama.com), run
`ollama pull llama3.2`, then set `Ollama:Enabled=true` and
`AI:PreferredProvider=Ollama`. Features that read photos need a vision model
(for example `ollama pull llama3.2-vision`, then `Ollama:Model=llama3.2-vision`).
Small local models are slower and less accurate than the cloud ones, so expect
simpler answers.

## Security

Every request re-checks that the account is active and the session current.
`POST /api/auth/change-password` (`currentPassword`, `newPassword`) ends every
other session; there is no screen for it yet. Sign-in and registration allow 20
tries a minute per IP, everything else is limited per user, and nothing is
queued (429 instead). Behind a reverse proxy set `ForwardedHeaders:Enabled=true`
(plus `ForwardedHeaders:KnownProxies` if it isn't on this machine), or every
visitor shares the proxy's IP. See `Startup/SecurityServiceCollectionExtensions.cs`.

## Local mode (no sign-in)

For running this app on your own machine with your own AI keys.
From `backend/People.Api` (the launch profile listens on http://localhost:5356):

```powershell
# Windows PowerShell
$env:LocalMode__Enabled = "true"; dotnet run
```

```bash
# macOS / Linux
LocalMode__Enabled=true dotnet run
```

The app opens straight in — no account, no password. One owner account is
created on first use (`LocalMode:OwnerName` sets its display name).

What `Middleware/LocalMode.cs` enforces, in code, when local mode is on:

- the app **refuses to start** if it listens on anything except
  localhost / 127.0.0.1 / ::1;
- every request gets **403** unless it comes from this machine (loopback),
  its `Host` header is `localhost` / `127.0.0.1` / `[::1]` with one of this
  app's own ports (this stops DNS-rebinding pages), it carries no proxy
  header (`X-Forwarded-*`, `Forwarded`, `X-Real-IP`, `Via`, …), and any
  `Origin` it sends is this app's own localhost origin (its backend port or
  Vite dev port);
- the owner session (`POST /api/auth/local-session`) also needs the header
  `X-Local-Session: 1`, which a cross-site form or script can't send.

So a website you visit can't reach the app or take its session, and ordinary
reverse proxies and tunnels (ngrok, cloudflared, nginx…) are refused because
they add forwarding headers. Not covered: other programs running as you on
this computer, or a tunnel that strips every forwarding header and rewrites
`Host` — don't put one in front of an app in local mode. The launcher's phone
access is a paired, HTTPS-only proxy built for this (see launcher/README.md).

Turn it off (the default) and sign-in works as normal. The owner account has

## Build and test

```bash
cd backend && dotnet build People.sln && dotnet test People.sln   # xUnit: logic + API tests on fixture databases
cd frontend && npx tsc -b --noEmit && npx eslint . && npx vitest run && npx vite build
```
