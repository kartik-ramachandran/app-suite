# InkReel

Napkin-style visual documents **plus the video enhancement**: turn a document —
and the images inside it — into a narrated video. Standalone full stack,
extracted from GenPrompt's Inkling with nothing shared at runtime.

| Piece | Path | Port |
|---|---|---|
| Frontend | `frontend/` (React 19 + Vite 7) | **5275** (strictPort) |
| Backend | `backend/InkReel.sln` (.NET 10) | **5322** |

## Features

**Documents (`/ink`)** — research a topic or paste text into a Markdown
document; highlight any passage and AI ranks 6 visual formats for it (flowchart,
mind map, cycle, timeline, SWOT, …); the chosen visual embeds inline. Restyle,
re-tone, flip variants, PNG per visual, Word / MMD / HTML / print-to-PDF export,
deck mode with PPTX export, up to 100 saved documents per user.

**Video Studio (`/video`)** — the enhancement:

| Setting | Options |
|---|---|
| Source | Upload PDF/DOCX/MD/TXT (with page range), a saved InkReel document, or a written description |
| Length | 30s, 1, 1.5, 2, 3, 4 min — drives scene count and narration word budget (~150 wpm) |
| Slide style | White on Navy, Clean Light, Hand-Drawn Education, Bauhaus Poster, Earthy Organic, Duotone |
| Brand colours | 8 preset palettes + custom primary/accent |
| Logo | PNG/WebP/JPEG ≤2 MB, top-left of every slide |
| Voice | 8 named voices with a vibe (Friendly, Gravelly, Firm, Informative, …) → Azure neural voices |
| Narration style | Explainer, Storyteller, Energetic, Calm |

**Images from the document:** PDF page images (PdfPig) and DOCX image parts are
extracted; the script writer is told how many figures exist and assigns them to
the scenes that discuss them; those slides render the figure on the right half.

### Pipeline

```
upload → DocumentExtractor (text + figures, page range)
       → VideoScriptService  (AI: N scenes, title/bullets/narration/imageIndex)
       → SpeechService       (Azure TTS per scene → MP3)
       → SlideRenderService  (SkiaSharp 1920×1080 PNG per scene)
       → ffmpeg              (per-scene MP4 timed to its narration, then concat)
       → videos/{jobId}/video.mp4
```

Runs in a `BackgroundService` off a bounded in-process queue; the page polls
job status. ffmpeg is called with an argument list, never a shell string.

### Cost guardrails (enforced server-side)

- Signed-in users only — no anonymous video generation
- One render in flight per user (409 otherwise)
- 20 videos per user per 24 hours (429 otherwise)
- Uploads ≤40 MB, logos ≤2 MB, source text capped at 24k chars into the script

## Running it

Requires **ffmpeg + ffprobe** on PATH (or set `Video:FfmpegPath` / `Video:FfprobePath`).

```powershell
cd backend/InkReel.Api
dotnet run      # launch profile: Development, http://localhost:5322
```

Same on macOS / Linux. To run as Production (e.g. a release build) set a
signing key first — the app refuses to start without one outside Development:
```powershell
$env:Jwt__Key = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))   # PowerShell
dotnet run -c Release --no-launch-profile --urls http://localhost:5322
```
```bash
Jwt__Key=$(openssl rand -base64 48) dotnet run -c Release --no-launch-profile --urls http://localhost:5322
```

```bash
cd frontend
npm install
npm run dev     # http://localhost:5275
```

## Configuration (`backend/InkReel.Api/appsettings.json`)

Copy `appsettings.example.json` → `appsettings.json`.

| Key | Needed for | Without it |
|---|---|---|
| `AzureOpenAI:*` or `OpenAI:ApiKey` | documents, visuals, video scripts | AI endpoints return 503 |
| `AzureSpeech:SubscriptionKey` + `Region` | video narration | videos render as timed silent slides; UI says so |
| `BraveSearch:ApiKey` | web-grounded research | falls back to DuckDuckGo instant answers |
| `Video:OutputDir` | where MP4s are written | defaults to `backend/InkReel.Api/videos/` |
| `Jwt:Key` | stable sessions | dev: random per-run key; prod: refuses to start |

## What phones home

Azure OpenAI / OpenAI (completions), Azure Speech (TTS), Brave Search or
DuckDuckGo (research), Google Fonts (handwriting faces in the browser). No
telemetry, analytics, or ads.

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
simpler answers. Voice transcription (Whisper) still needs an OpenAI key.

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
From `backend/InkReel.Api` (the launch profile listens on http://localhost:5322):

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
no password, so it can't be signed in to once local mode is off.
## Build / verify

```bash
cd backend/InkReel.Api && dotnet build
cd frontend && npx tsc -b && npm run build
```

No unit tests, same as the parent repo. Not yet run end-to-end.

## Chat with a source

**Chat with a source** (`/chat`) lets you add a PDF, a Word file or a YouTube link and
ask questions about it. Answers use only that source and cite where they came from:
the page for documents, the timestamp (with a link that jumps there) for videos.

- Backend: `Controllers/SourceChatController.cs` (`/api/sources`). Passages are picked
  by keyword scoring, so no embeddings or vector database are needed, and it works on
  every provider, including a local Ollama model.
- YouTube needs the video to have captions. Scanned PDFs need OCR first.
- Uses [YoutubeExplode](https://github.com/Tyrrrz/YoutubeExplode) (MIT) to read captions.
