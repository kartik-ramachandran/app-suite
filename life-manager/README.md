# Life Manager

Check-ins, goals, decisions, relationships, voice journal, and your medicine cabinet.

Standalone full stack extracted from GenPrompt by `tools/standalone/extract.py`.
All code is copied from the parent app — nothing is stubbed. Regenerate with:

```bash
python tools/standalone/extract.py life-manager
```

| Piece | Path | Port |
|---|---|---|
| Frontend | `frontend/` (React 19 + Vite 7) | **5279** (strictPort) |
| Backend | `backend/LifeManager.Api.sln` (.NET 8) | **5326** |

## Pages

| Route | Nav label | Source |
|---|---|---|
| `/life-tracker` | Life Tracker | `LifeTracker` |
| `/medicine` | Medicine Cabinet | `MedicineCabinet` |

## Backend

- Controllers: LifeTrackerController, LifeVoiceController, MedicineController, ModuleVoiceController, NextActionController, UpcomingController
- EF entities (15): KnowledgeNode, LifeCheckIn, LifeCloudLink, LifeDecision, LifeEvidence, LifeGoal, LifeRelationship, LifeScenario, LifeVoiceEntry, MeetingSession, Prompt, PromptApproval, Team, TeamMember, User
- Raw-SQL tables bootstrapped at startup: LifeCheckIns, LifeCloudLinks, LifeDecisions, LifeEvidence, LifeGoals, LifeRelationships, MeetingSessions, TravelGuides, UserTravelPrefs
- Background services: none
- 30 source files copied from the parent

## Running it

```bash
cd backend/LifeManager.Api
cp appsettings.example.json appsettings.json   # then fill in keys
ASPNETCORE_URLS=http://localhost:5326 dotnet run --no-launch-profile
```

```bash
cd frontend
npm install
npm run dev     # http://localhost:5279
```

Fresh SQLite database (`lifemanager.db`) on first run — register an account through the UI.

## Differences from the parent app

- KnowledgeWeaverService (the cross-module knowledge graph) is removed: items are no longer mirrored into a Cosmos graph.
- Auth is email/password only (no Google/Microsoft OAuth, referrals, or password-reset email).
- Links to modules that live in other apps redirect to this app's home page.
- Every API prefix the frontend calls is served by this backend.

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

For running this app on your own machine with your own AI keys:

```bash
LocalMode__Enabled=true ASPNETCORE_URLS=http://localhost:5326 dotnet run --no-launch-profile
```

The app opens straight in — no account, no password. One owner account is
created on first use (`LocalMode:OwnerName` sets its display name).

Local mode only works on this machine, and that is enforced in code
(`Middleware/LocalMode.cs`), not by a setting you could forget:

- the app **refuses to start** if it is listening on anything except
  localhost / 127.0.0.1 / ::1;
- any request that doesn't come from this machine gets **403**, so a proxy,
  tunnel or port-forward still can't put a no-sign-in app on the internet.

Turn it off (the default) and sign-in works as normal. The owner account has
no password, so it can't be signed in to once local mode is off.

## Build / verify

```bash
cd backend/LifeManager.Api && dotnet build
cd frontend && npx tsc -b && npm run build
```

No unit tests, same as the parent repo.

## Talk it through (voice journal companion)

In the **Voice journal** panel, **Talk it through** starts a short spoken conversation:
the companion asks one question at a time, you answer out loud, and at the end the whole
conversation becomes today's journal entry (you still review what gets added to your tracker).

- Listening and speaking happen in the browser (Web Speech API), so no audio is uploaded and
  no transcription key is needed. Works in Chrome and Edge; elsewhere you can type your answers.
- Backend: `Controllers/LifeVoiceAgentController.cs` (`/api/lifetracker/voice-agent/reply`).
  Runs on any provider, including a free local Ollama model. Everything said is checked by the
  same safety screen as the journal, and a crisis gets helpline information instead of a question.
