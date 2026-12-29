# Contract Explainer

An Atrium app: its own React 19 + Vite frontend and .NET 10 backend with its own SQLite database, on ports **5317** (frontend) and **5367** (backend).

Upload a lease, employment contract, membership or any agreement (PDF or Word,
up to 10 MB) and get the terms in plain language, the key dates — including when
you'd have to give notice — and the points worth asking about, each tied to the
exact words in the contract. It explains; it is not legal advice.

- **Keep or don't keep** — keep the contract (file, text, analysis; delete any
  time) or analyse without keeping, in which case nothing is written at all.
- **Scanned PDFs** — pages with no text are rendered (PDFium) and read through the
  vision model; the result is marked as read from images.
- **Long contracts** — analysed in overlapping chunks split at clause boundaries,
  then merged.
- **Verified quotes** — every quote the model gives is located in the text
  (whitespace, quote-style, dash and case tolerant, ellipses allowed); a quote
  that isn't there is not shown.
- **Computed notice deadlines** — worked out by us from the stated notice period
  and the end or renewal date, never by the model.
- **Dates** — confirm, correct, add or remove.

## Running it

Atrium starts it for you (local mode, its own data folder). By hand:

```powershell
./start.ps1 -Local     # Windows: backend + Vite dev server, no sign-in, this computer only
bash start.sh --local  # macOS / Linux
```

or `cd backend/ContractExplainer.Api` → `dotnet run` (Development, http://localhost:5367) and
`cd frontend` → `npm install` → `npm run dev` (http://localhost:5317, proxies `/api`).

Outside Development the backend refuses to start without `Jwt__Key`.

## Data

Atrium passes `APP_DATA_DIR` (this app's folder in Atrium's data folder) and
`ConnectionStrings__DefaultConnection=Data Source=<APP_DATA_DIR>/app.db`.
Users comes from the EF model (EnsureCreated + `Data/SchemaReconciler.cs`); the
app's own tables are raw SQL with `IF NOT EXISTS` (`Data/AppTables.cs`).

**AtriumUpcoming**: a kept contract's *confirmed* dates, rewritten whenever its
dates change (Source `contract-explainer`, ItemId = contract id, Route
`/contracts/<id>`). Local mode only (or `Atrium:ShareUpcoming=true`).

## AI providers

Claude, Azure OpenAI, OpenAI or a local Ollama model, whichever Atrium passes.
Without one: a contract can still be kept (and explained later with "Analyse
again"), dates added by hand; analysing without keeping and reading a scan say
"AI isn't set up".

## Security

Every controller is `[Authorize]`; every by-id read, update and delete is scoped
to the signed-in user (404 otherwise). Local mode is loopback-only
(`Middleware/LocalMode.cs`). Errors never echo exception text. The analyse endpoints are rate limited and uploads capped at 10 MB. AI output is shown as plain text, never HTML.

## Checks

```bash
cd backend && dotnet test ContractExplainer.slnx
cd frontend && npx tsc -b --noEmit && npx eslint . && npx vitest run && npx vite build
python tools/standalone/security_check.py contract-explainer
```
