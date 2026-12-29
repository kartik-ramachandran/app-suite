# Home Inventory

Everything you own, room by room, with what it cost or is worth, ready for a
contents-insurance claim.

## What's inside

- **Rooms and items**: brand, model, serial number, quantity, purchase date and
  price, estimated value, notes, a photo.
- **Photograph a room**: the AI lists what it can see with a replacement value
  range; you tick and edit what to keep (values stay marked as estimates).
- **Totals per currency** (currencies are never added together), per room and overall.
- **Exports**: CSV, and the insurance report as PDF (headless Chrome, Chromium or
  Edge, locked down the way PDF Services does it: no scripts, no network, a strict
  CSP) or as a printable HTML page when there's no browser.
- **Receipts and warranties** from Money Manager: suggested matches for each item
  (shared words, a nearby date, the same price) that you confirm.

## Reading Money Manager

Under Atrium every app's data folder sits side by side, so Money Manager's
database is `../money-manager/app.db` from `APP_DATA_DIR`. It is opened
**read-only** (`Mode=ReadOnly`) and never written; only `Users` (to find you by
email), `Receipts` (Id, UserId, Merchant, PurchaseDate, Currency, Total, ItemsJson)
and `Warranties` (Id, UserId, Product, Brand, Retailer, PurchaseDate, ExpiryDate)
are read, never photos. If Money Manager isn't there, or lacks those tables, the
links section says so and everything else works (`Features/MoneyManagerSource.cs`).

Ported from GenPrompt's Inventory module (`Features/`, `Controllers/InventoryController.cs`,
`frontend/src/inventory/`).

## Running it

```powershell
./start.ps1 -Local     # Windows: backend on http://localhost:5358, screens on http://localhost:5308, no sign-in
./start.ps1            # with email/password sign-in
```
```bash
bash start.sh --local  # macOS / Linux
```

Atrium starts it the same way (Development, `LocalMode__Enabled=true`,
`ASPNETCORE_URLS=http://localhost:http://localhost:5358`) and gives it its own data folder in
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
