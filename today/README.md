# Today

One morning page for your Atrium apps: what is due or overdue, today's
meetings and open follow-ups, plants to water, people to catch up with and
birthdays, and what finished since yesterday. Each item links to the app that
owns it. An optional AI summary sits on top, and an optional morning
notification arrives at the time you choose.

Ports: screens **5305**, service **5355**. Today keeps almost nothing of its
own: it reads the other apps' data where it already lives.

## Where the data comes from

Under Atrium every app has its own data folder with an `app.db`, side by side
(`APP_DATA_DIR` is this app's; its parent holds them all). Today opens the
others **read-only** (`Mode=ReadOnly`, `Services/Atrium/SiblingDb.cs`) and never
writes them. Each app has its own accounts, so rows are matched to you by your
email in that app's `Users` table (in local mode every app's owner is
`owner@local.invalid`).

| Section | App | Tables and columns |
|---|---|---|
| Due and overdue (next 14 days) | money-manager | `Bills` (`Biller`, `DueDate`, `Amount`, `Currency`, `Recurring`, `Category`), `Warranties` (`Product`, `ExpiryDate`, `Brand`, `Retailer`) |
| | life-manager | `Medicines` (`Name`, `ExpiryDate`, `Strength`) |
| | every app | `AtriumUpcoming` (`Source`, `ItemId`, `Title`, `Detail`, `Date`, `Route`), the suite's shared list of dated items; `people` rows go to the People section |
| Today's calendar | meeting-manager | `CalendarEvents` (`Title`, `Location`, `MeetingLink`, `StartDateTime`, `EndDateTime`, `Timezone`, `IsAllDay`) |
| Open follow-ups | meeting-manager | `MeetingFollowUps` (`Title`, `Owner`, `DueDate`, `Status`, `FollowUpType`) |
| Plants to water | plant-doctor | `Plants` (`Name`, `Nickname`, `WaterEveryDays`, `LastWatered`) |
| People | people | `AtriumUpcoming` rows with `Source = 'people'` (`ItemId` `<id>:birthday` or `<id>:reconnect`) |
| Since yesterday | every app that keeps one | `ModuleJobs` (`Title`, `Status`, `CreatedAt`, `CompletedAt`), the apps' job log and notifications |

A missing database, table or column means "that app isn't set up": the
section shows a short note and the rest of the page works. `AtriumUpcoming`
rows carry no account, so they are shown to Atrium's owner account only.
The same item listed twice (an app's own table and its `AtriumUpcoming`) is shown once.

**Links.** Atrium opens a link to another app's localhost address in your
browser. Today links to `http://localhost:<port><route>`: the app's screens
port when something answers there (run from source), otherwise its service
port (a published build serves its screens there). Ports come from a built-in
list of the suite's apps plus, when run from source, every app folder in the
repository. A route another app stored is used only if it is a plain path;
anything else falls back to the app's home page.

## Morning notification

Choose a time and time zone under **Morning notification**. A background job
(`Services/Briefing/MorningNotifier.cs`) checks every minute and, once a day
after that time, files a notification (`TodayNotifications`). Atrium apps have
no bridge to the desktop, so the page delivers it: while Today is open it
checks every minute and shows a **system notification** through the browser's
Notification API (Atrium allows notifications for its apps; you are asked
once), and the next time you open Today it is waiting as a banner until you
dismiss it.

## AI summary

**Summarise my day** writes three sentences from the briefing's text and caches
them for the day (`BriefingSummaries`); tick "Write an AI summary" to have it
written on open. Without an AI provider the page says "AI isn't set up" and
everything else works.

## Running it

```powershell
./start.ps1 -Local     # service (Development, :5355) + screens (:5305), no sign-in
```

```bash
bash start.sh --local
```

By hand: `cd backend/Today.Api; dotnet run` and `cd frontend; npm install; npm run dev`.
Outside Development the service refuses to start without `Jwt__Key`.
Set `APP_DATA_DIR` to a folder inside an Atrium-style data root to see the other
apps' data (Atrium does this for you).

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
From `backend/Today.Api` (the launch profile listens on http://localhost:5355):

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
cd backend && dotnet build Today.sln && dotnet test Today.sln   # xUnit: logic + API tests on fixture databases
cd frontend && npx tsc -b --noEmit && npx eslint . && npx vitest run && npx vite build
```

The API tests run the app on a temp SQLite file with `APP_DATA_DIR` in a temp
data root holding fixture databases for the apps above, and check that those
files are byte-for-byte unchanged afterwards.
