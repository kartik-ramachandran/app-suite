# Local Models

An Atrium app for the Ollama models your other Atrium apps can run on this computer.

| | Port |
|---|---|
| Screens (Vite) | 5314 |
| Service (.NET 10) | 5364 |

## What it does

- **Status**: whether Ollama answers, its version, and what Atrium gives the apps
  (whether they use Ollama, and which model).
- **Installed models** with size, family, parameters and quantisation.
- **Pull** a model with live progress (Ollama's progress relayed as server-sent events,
  known fields only) and **cancel** (closing the request stops the pull).
- **Delete** a model, with an inline confirmation.
- **Try** a prompt and see tokens per second (generated tokens over generation time).
- **Use for all apps**: choose the model every app uses on Ollama (see below).

Ported from GenPrompt's `Modules/LocalModels`; the per-feature assignment table is left
out, because one app can't change another app's routing.

## Which Ollama

The same one Atrium gives every app: Atrium starts each app with `Ollama__Enabled=true`,
`Ollama__BaseUrl` and `Ollama__Model` when *Use a local model* is on in its Settings.
This app reads those keys (default `http://localhost:11434`) and manages that Ollama even
while the apps' use of it is off. Only an address on this computer (localhost,
127.0.0.1, ::1) is ever called; the HTTP client uses no proxy and follows no redirects.
The address is changed in Atrium's Settings, not here.

## "Use for all apps"

Atrium's settings belong to the launcher (sealed in its own folder), so this app
doesn't change them. It writes its choice to
`<APP_DATA_DIR>/use-for-all-apps.json`:

```json
{ "model": "qwen2.5:7b", "baseUrl": "http://localhost:11434", "savedAt": "2026-12-29T09:00:00Z" }
```

Until Atrium reads that file, the page says the choice is waiting and how to set the
same model in Atrium's Settings → AI → Ollama model. Deleting the chosen model clears it.

## Run it

```powershell
./start.ps1 -Local          # Ollama at http://localhost:11434
```

## Security

Every API controller is `[Authorize]`; local mode is loopback-only. Model names are
validated; error responses carry messages written for people, never exception text.
Pulls are limited to 30 an hour and test prompts to 240, per user.

## Tests

```bash
cd backend && dotnet test          # settings, loopback rule, names, tokens/s, API with a fake Ollama
cd frontend && npx vitest run && npx tsc -b --noEmit && npx eslint . && npx vite build
```
