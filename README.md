<p align="center"><img src="docs/screenshots/atrium-logo.png" alt="Atrium" width="420"></p>

# Atrium — 43 AI apps on your own computer

**Atrium** is a desktop app that holds a suite of 43 AI apps in one window: PDF
tools with OCR, email signatures, a pantry and recipe manager, a plant doctor,
study tools, a research lab and more. It opens them, keeps them ready, and gives
them AI from the service you choose — **Claude** (your Claude Code sign-in, or an
API key), **OpenAI**, **Azure OpenAI**, or a **free model on your own computer
through [Ollama](https://ollama.com)**.

Everything runs on your computer. The apps only answer on this machine, and
your documents and data stay here; the only thing sent anywhere is what you
ask the AI service you picked (nothing at all with Ollama).

![Atrium home screen in the new look](docs/screenshots/atrium.png)

## Download

**[Download Atrium for Windows](https://github.com/kartik-ramachandran/app-suite/releases/latest)** — run `Atrium-Setup-1.3.1.exe`.

- It installs for your user only (no administrator rights needed) and adds
  Atrium to the Start menu.
- The installer isn't code-signed yet, so Windows SmartScreen may say it
  "protected your PC": choose **More info → Run anyway**.
- Everything is included: the apps come ready to use, and there is nothing else to
  install. Atrium sets them up the first time it starts.

Then choose your AI in **Settings**:

| Choice | What you need |
|---|---|
| **Claude on this computer** | [Claude Code](https://claude.com/claude-code) installed and signed in. Atrium finds it — no key. |
| **Claude** with a key | An Anthropic API key |
| **OpenAI** | An OpenAI API key |
| **Azure OpenAI** | Your Azure endpoint, key and deployment |
| **Ollama** | [Ollama](https://ollama.com) running, with a model pulled (e.g. `ollama pull llama3.2`). Free; nothing leaves your computer. |

You can set several; the preferred one answers first and the others step in if
it's unavailable. Keys are kept on your computer only.

## What Atrium does

- **One click.** Press **Open** and the app opens in a tab inside Atrium,
  ready to use. Apps stay ready in the background; **Close** (↻) closes an app
  and starts it again fresh, and an app that crashes is restarted by itself.
- **Plain language.** No ports or logs in your face. If something's missing,
  Atrium says what in plain words, with a download link.
- **From your phone.** Pair your phone on the same Wi-Fi to open the
  apps from there.
- **Tray, sign-in start and notifications**, all optional in Settings.

## The apps

| App | What it does |
|---|---|
| **Travel Manager** | Trip planning, flight prices and live travel intel, with wardrobe-aware packing lists. |
| **Wardrobe Manager** | Catalogue clothes from photos, get outfits for the weather, build packing lists. |
| **InkReel** | Napkin-style visual documents, plus Video Studio: documents into narrated videos. |
| **Kitchen Manager** | Your pantry, your recipes, and allergy-aware cooking in one place. |
| **Money Manager** | Bills, receipts, expenses, and warranties — snapped once and tracked for you. |
| **Study Manager** | Turn any topic or notes into 50 learning formats with spaced-repetition review. |
| **Life Manager** | Check-ins, goals, decisions, relationships, voice journal, and your medicine cabinet. |
| **Plant Doctor** | Snap a plant to identify it, diagnose problems, and get a care plan with watering reminders. |
| **Card Scanner** | Snap a business card and get a ready-to-save contact. |
| **Label Scanner** | Snap a food or product label and get a verdict against your diet and allergies. |
| **Price Checker** | Snap a product and compare what it costs elsewhere. |
| **Room Redesign** | Photograph a room and get a redesign plan. |
| **Email Tasks** | Turn an email or screenshot into a clean task list. |
| **Whiteboard Digitizer** | Turn a photo of a whiteboard or handwritten page into clean notes and action items. |
| **Event Planner** | Plan events, find gifts, and draft proposals with AI. |
| **Book Reader** | Upload a book and hear it read in a cast of character voices. |
| **Meeting Manager** | Calendar sync, live meeting capture, follow-ups, and availability. |
| **Interaction Intelligence** | Turn any recorded call or consult into transcripts, summaries, and next steps. |
| **Prism** | Upload a messy spreadsheet and let AI agents profile, map, and clean it. |
| **EMMD Studio** | Write, seal, and verify Enhanced Markdown documents. |
| **Cosmos** | Your knowledge cosmos: everything you capture, linked into one graph. |
| **Research Lab** | Deep research and agent swarms on any question. |
| **Agent Hub** | Build agents, chat with bots, orchestrate runs, and connect MCP tools. |
| **Prompt Studio** | The prompt operating system: build, version, test, chain, and evaluate prompts. |
| **Media Studio** | Generate images and media with AI. |
| **Content Studio** | Turn one idea into a full pack of social posts. |
| **Kit Builder** | Assemble your company's AI kit and workspace. |
| **Colony** | See every coding-agent session on this machine as a living crew. |
| **PDF Services** | Convert, merge, split, shrink, protect and redact PDFs — and read scanned pages with OCR. All on this computer. |
| **Signature Studio** | Email signatures designed by AI from your details and logo or photo — ten at a time, shortlist the best, copy into Gmail or Outlook. |
| **Today** | One morning page: what is due, today's meetings and follow-ups, plants to water and people to catch up with, from all your apps. |
| **People** | Everyone you know from cards, Life Manager and meetings in one place, with catch-up and birthday nudges. |
| **Home & Garage** | Vehicle registration, inspection, insurance and services, plus the jobs around the house that come round again. |
| **Home Inventory** | Everything you own, room by room, with values, receipts and an insurance report. |
| **Pet Care** | Vaccinations, vet visits, medications and weight for every pet, with reminders. |
| **Subscriptions** | Find the recurring charges in your bank statements, see what they cost, and decide which you still use. |
| **Tax Pack** | Your receipts, bills and subscription charges as categorised yearly totals for your accountant. Not tax advice. |
| **AI Usage** | Tokens and estimated cost of the AI calls your Atrium apps make, by day, app and model. |
| **Backup & Restore** | Back up every app’s data into one encrypted file — on demand or daily — and restore the apps you choose, with a rollback copy. |
| **Local Models** | Pull, try and remove the Ollama models your apps run on this computer, and choose the one every app uses. |
| **Job Hunt** | CV versions, job ads, honest tailoring with a claim check, an applications board and spoken interview practice. |
| **Fitness Log** | Workouts, estimated maxes, pace and records, body weight, and your Kitchen Manager meals beside your training. |
| **Contract Explainer** | Contracts in plain language, with verified quotes, computed notice deadlines and reminders. Not legal advice. |

Also included:

| PDF Services | Signature Studio |
|---|---|
| ![PDF Services](docs/screenshots/pdf-services.png) | ![Signature Studio](docs/screenshots/signature-studio.png) |
| Convert, merge, split, shrink, protect and redact PDFs, fill forms, and read scans with OCR ([Tesseract](https://github.com/UB-Mannheim/tesseract/wiki)). | Ten AI-designed email signatures from your details and logo or photo; shortlist the best and copy them into Gmail or Outlook. |

## Run from source

You need Node.js 20+ and the .NET 10 SDK.

```bash
git clone https://github.com/kartik-ramachandran/app-suite.git
cd app-suite/launcher
npm install
npm start
```

Build the Windows installer yourself with `npm run dist` (in `launcher/`); it
lands in `launcher/dist/`.

Each app is a full stack of its own — a React + Vite frontend and a .NET
backend — and can also run alone; its README lists its ports and settings.

### Settings every app understands

| Setting (env var) | What it does |
|---|---|
| `AI__PreferredProvider` | `Claude`, `Azure`, `OpenAI` or `Ollama` — which answers first |
| `Anthropic__ApiKey`, `Anthropic__Model`, `Anthropic__BaseUrl` | Claude |
| `OpenAI__ApiKey`, `OpenAI__DefaultModel` | OpenAI |
| `AzureOpenAI__Endpoint`, `AzureOpenAI__ApiKey`, `AzureOpenAI__DeploymentName` | Azure OpenAI |
| `Ollama__Enabled`, `Ollama__BaseUrl`, `Ollama__Model` | A local model through Ollama |
| `LocalMode__Enabled` | `true` = no sign-in, this machine only |

Atrium sets these for every app from its Settings. To run an app by hand, copy
`appsettings.example.json` to `appsettings.json` in its backend folder, or set
the variables. `appsettings.json` is git-ignored, so keys never get committed.

## Licence

MIT — see [LICENSE](LICENSE). Open Sans is bundled under the SIL Open Font
License 1.1. PDF Services builds on Document Suite (MIT).
