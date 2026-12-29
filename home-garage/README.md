# Home & Garage

Your vehicles' registration, inspection (WOF, MOT…), insurance renewal and
services, and the jobs around the house that come round again.

## What's inside

- **Vehicles**: make, model, plate, VIN, km or miles; registration, inspection and
  insurance dates; a service interval in months and/or distance, whichever comes
  first (the distance date is projected from your odometer readings).
- **Service history** with cost, garage and a receipt photo; odometer readings.
- **Home maintenance**: repeating jobs (every N months), a "done" log that rolls
  the next date on, and one-click suggestions (smoke alarms, gutters, filters…).
- **Snap a document**: photograph a registration, inspection certificate,
  insurance renewal or service invoice and the form is filled in for you to check.

Ported from GenPrompt's HomeLog module (`Features/`, `Controllers/HomeLogController.cs`,
`frontend/src/garage/`).

## Shared with other Atrium apps: AtriumUpcoming

Dated items go into the table `AtriumUpcoming` in this app's own database, for
other apps (Today) to read read-only: `Id`, `Source` (`home-garage`), `ItemId`,
`Title`, `Detail`, `Date` (yyyy-MM-dd), `Route` (a path in this app), `UpdatedAt`,
plus `UserId` (the owner). An item's rows are rewritten whenever it changes, and
everything is re-checked at start-up and every six hours (some dates move with
the calendar). ItemIds: `vehicle:{id}:registration|inspection|insurance|service`, `task:{id}`.

## Running it

```powershell
./start.ps1 -Local     # Windows: backend on http://localhost:5357, screens on http://localhost:5307, no sign-in
./start.ps1            # with email/password sign-in
```
```bash
bash start.sh --local  # macOS / Linux
```

Atrium starts it the same way (Development, `LocalMode__Enabled=true`,
`ASPNETCORE_URLS=http://localhost:http://localhost:5357`) and gives it its own data folder in
`APP_DATA_DIR`, with the database at `app.db` there. Run on its own, the database
is `app.db` next to the program. Outside Development the backend refuses to start
without `Jwt__Key`.

## AI providers

Photo reading runs on **Claude**, **Azure OpenAI**, **OpenAI** or a **local model
through Ollama**, whichever is configured (Atrium passes its own AI settings):
`Anthropic__ApiKey`, `AzureOpenAI__Endpoint` + `AzureOpenAI__ApiKey`,
`OpenAI__ApiKey`, or `Ollama__Enabled=true` (a vision model such as
`llama3.2-vision`). `AI__PreferredProvider` picks one when several are set
(`Services/AiChatClients.cs`). **Without AI everything still works**: the photo
buttons answer "AI isn't set up" and you fill the form in by hand. A photo only
ever prefills a form; nothing the model says is saved until you save it, and it
is shown as plain text.

## Security

Local-mode guard (`Middleware/LocalMode.cs`, loopback only, own origins only),
every API `[Authorize]`, every read, change and delete scoped to the signed-in
account (another account's id is 404), photos served only to their owner (the
screens fetch them with the session), photo uploads capped (3 MB image, 4.5 MB
request), AI endpoints rate limited, no exception text in responses. See
`Startup/SecurityServiceCollectionExtensions.cs`.

## Build / verify

```bash
cd backend && dotnet build && dotnet test
cd frontend && npm install && npx tsc -b --noEmit && npx eslint . && npx vite build
```

## Schema

`Users` is the only EF entity (EnsureCreated + `Data/SchemaReconciler.cs`). The
feature tables are raw SQL with `CREATE TABLE IF NOT EXISTS` in `Data/Schema.cs`,
so a wiped database heals itself and nothing is ever dropped. SQLite only.
