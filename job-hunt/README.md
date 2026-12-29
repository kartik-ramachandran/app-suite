# Job Hunt

An Atrium app: its own React 19 + Vite frontend and .NET 10 backend with its own SQLite database, on ports **5315** (frontend) and **5365** (backend).

Keep your CV versions and the job ads you're interested in, tailor a CV and cover
letter to an ad **without inventing anything**, track every application on a
board, and practise your interview answers out loud.

- **CVs** — paste, or upload PDF / Word / text; versions; copy as a new version.
- **Job ads** — paste the text, or give a link: the page is read through the
  guarded outbound client (no private, loopback or link-local addresses, size
  and time capped), for you to review before saving.
- **Tailor** — the AI rewrites the CV and writes a letter using only your CV's
  facts; our own claim checker then flags every employer, date or number that
  isn't in the original. Side-by-side and word-diff views. Export as Word (OpenXml)
  or PDF (the Chrome / Edge on this computer, headless through `ProcessRunner`,
  JavaScript off, network refused, our own HTML-encoded markup pinned by a CSP).
- **Applications** — board (drag between columns) or list; applied, interview and
  follow-up dates; linked ad, CV and tailored version.
- **Interview practice** — likely questions for the role, answer typed or
  **spoken** (the recorder from Life Manager; whisper transcription, audio not
  kept), feedback on situation / task / action / result, specifics, length and
  relevance, and a stronger answer built only from what you said.

## Running it

Atrium starts it for you (local mode, its own data folder). By hand:

```powershell
./start.ps1 -Local     # Windows: backend + Vite dev server, no sign-in, this computer only
bash start.sh --local  # macOS / Linux
```

or `cd backend/JobHunt.Api` → `dotnet run` (Development, http://localhost:5365) and
`cd frontend` → `npm install` → `npm run dev` (http://localhost:5315, proxies `/api`).

Outside Development the backend refuses to start without `Jwt__Key`.

## Data

Atrium passes `APP_DATA_DIR` (this app's folder in Atrium's data folder) and
`ConnectionStrings__DefaultConnection=Data Source=<APP_DATA_DIR>/app.db`.
Users comes from the EF model (EnsureCreated + `Data/SchemaReconciler.cs`); the
app's own tables are raw SQL with `IF NOT EXISTS` (`Data/AppTables.cs`).

**AtriumUpcoming** (the suite's shared table for dated items): the interview and
follow-up dates of open applications, rewritten whenever an application changes
(Source `job-hunt`, ItemId = application id, Route `/applications`). Filled in
local mode only (or `Atrium:ShareUpcoming=true`), since the table has no user column.

## AI providers

Claude, Azure OpenAI, OpenAI or a local Ollama model, whichever Atrium passes
(`Services/AiChatClients.cs`). Without one, tailoring and practice feedback say
"AI isn't set up" and everything else works. Spoken answers need an OpenAI key
(whisper-1) or an Azure OpenAI whisper deployment (`AzureOpenAI:WhisperDeployment`);
otherwise answers are typed.

## Security

Every controller is `[Authorize]`; every by-id read, update and delete is scoped
to the signed-in user (404 otherwise). Local mode is loopback-only
(`Middleware/LocalMode.cs`). Errors never echo exception text. AI and transcription endpoints are rate limited; uploads are capped (10 MB CVs, 24 MB audio). AI output is shown as plain text, never HTML.

## Checks

```bash
cd backend && dotnet test JobHunt.slnx
cd frontend && npx tsc -b --noEmit && npx eslint . && npx vitest run && npx vite build
python tools/standalone/security_check.py job-hunt
```
