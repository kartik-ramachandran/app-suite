# Prompt Studio

The prompt operating system: build, version, test, chain, and evaluate prompts.

Standalone full stack extracted from GenPrompt by `tools/standalone/extract.py`.
The code is copied from the parent app; the only stubs are listed under
"Differences from the parent app". Regenerate with:

```bash
python tools/standalone/extract.py prompt-studio
```

| Piece | Path | Port |
|---|---|---|
| Frontend | `frontend/` (React 19 + Vite) | **5297** (strictPort) |
| Backend | `backend/PromptStudio.Api.sln` (.NET 10) | **5347** |

## Pages

| Route | Nav label | Source |
|---|---|---|
| `/prompts` | Prompts | `Dashboard` |
| `/create-prompt` | Create | `CreatePrompt` |
| `/chains` | Chains | `Chains` |
| `/chain-builder` | Chain builder | `ChainBuilder` |
| `/personas` | Personas | `Personas` |
| `/persona-library` | Persona library | `PersonaLibrary` |
| `/skills` | Skills | `Skills` |
| `/collections` | Collections | `Collections` |
| `/evaluations` | Evaluations | `Evaluations` |
| `/history` | History | `History` |
| `/import-prompt` | Import | `PromptImport` |

## Backend

- Controllers: AssistController, ChainsController, CollectionsController, EvaluationsController, ExecutionsController, FilesController, MemoryController, PersonasController, PromptBuilderController, PromptControllerBase, PromptImportController, PromptRunsController, PromptsController, PublicPromptsController, SkillsController, TeamsController, TestSuitesController, TracesController
- EF entities (31): Agent, AppUsage, ChainEdge, ChainNode, CollectionItem, FileAttachment, KnowledgeNode, Organization, OrganizationInvitation, OrganizationMember, Persona, Prompt, PromptApproval, PromptAuditEvent, PromptChain, PromptCollection, PromptEvaluation, PromptExecution, PromptTrace, PromptVersion, Skill, Team, TeamMember, TestCase, TestCaseResult, TestSuite, TestSuiteRun, TraceAlertRule, User, UserAiSettings, UserMemory
- Raw-SQL tables bootstrapped at startup: none (controllers self-ensure)
- Background services: TestSuiteSchedulerService
- Seed data: PersonaTemplateSeeder, LibraryContentSeeder
- Database: SQLite only. New tables and
  columns are added to an existing database at startup (`Data/SchemaReconciler.cs`).
- 84 source files copied from the parent

## Running it

Needs the .NET 10 SDK and Node.js 20+.

**One command** (backend + frontend; Ctrl+C stops both; creates
`appsettings.json` from the example on first run):

```powershell
./start.ps1            # Windows PowerShell / pwsh
./start.ps1 -Local     # local mode: no sign-in, this computer only
```

```bash
bash start.sh          # macOS / Linux
bash start.sh --local
```

**By hand** — backend (the launch profile runs it in Development on
http://localhost:5347):

```powershell
cd backend/PromptStudio.Api
Copy-Item appsettings.example.json appsettings.json   # then fill in keys
dotnet run
```

```bash
cd backend/PromptStudio.Api
cp appsettings.example.json appsettings.json   # then fill in keys
dotnet run
```

Frontend, in a second terminal:

```bash
cd frontend
npm install
npm run dev     # http://localhost:5297
```

**Production** (one process serving the built frontend): build the frontend,
copy `frontend/dist` into `backend/PromptStudio.Api/wwwroot`, and run the backend with a
real signing key — outside Development it refuses to start without one:

```powershell
$env:Jwt__Key = "<a random secret of 32+ characters>"
dotnet run -c Release --no-launch-profile --urls http://localhost:5347
```

```bash
Jwt__Key="<a random secret of 32+ characters>" dotnet run -c Release --no-launch-profile --urls http://localhost:5347
```

The App Launcher (`launcher/`) does all of this for you, including the key.

Fresh SQLite database (`promptstudio.db`) on first run — register an account through the UI.

## Differences from the parent app

- KnowledgeWeaverService (the cross-module knowledge graph) is removed: items are no longer mirrored into a Cosmos graph.
- Auth is email/password only (no Google/Microsoft OAuth, referrals, or password-reset email).
- Links to modules that live in other apps redirect to this app's home page.
- Stubbed: the Agent Stage office animation (`gamefield/AgentStage.tsx`) renders nothing, and the 3D office floor is not shipped.
- Frontend calls with no backend in this app (these features will error until wired): `/auth/exchange-code`, `/auth/forgot-password`, `/auth/google-login`, `/auth/resend-verification`, `/auth/reset-password`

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

## Local mode (no sign-in)

For running this app on your own machine with your own AI keys.
Quickest: `./start.ps1 -Local` (PowerShell) or `bash start.sh --local`
starts backend and frontend together. By hand:
From `backend/PromptStudio.Api` (the launch profile listens on http://localhost:5347):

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
cd backend/PromptStudio.Api && dotnet build
cd frontend && npx tsc -b && npm run build
```

This app has no unit tests of its own; the generator's tests are in
`tools/standalone/tests`.
