# AI Usage

Tokens and estimated cost of the AI calls your Atrium apps make, by day, app,
feature, provider and model, with a CSV export. An Atrium app: React 19 + Vite
frontend on **5312**, .NET 10 API on **5362**, its own SQLite database.

> Costs are estimates at list prices from the price table in this app, not a bill.

## Where the numbers come from

Every Atrium app keeps its own database at `<Atrium data>/<app>/app.db`, next to
this app's `APP_DATA_DIR`. Each one is opened **read-only** (`Mode=ReadOnly`) and
never written. Apps whose AI client records usage write one row per call to
`PromptTraces`:

- the generated apps (Money Manager, Kitchen Manager, Prism, Cosmos, Research
  Lab, …): `AIUsageRecorder` and `ModelExecutionService` write `PromptTraces`
  (UserId, PromptName, Source, Model, Provider, InputTokens, OutputTokens,
  TotalTokens, CreatedAt; usually only the total is known);
- Subscriptions and Tax Pack: their `AiText` client writes the same table with
  the input/output split.

Apps without a `PromptTraces` table (Travel Manager, Wardrobe Manager, InkReel,
PDF Services, Signature Studio, Colony) are listed as **doesn't record usage**;
a folder with no database yet as "not opened yet". Only each app's local owner's
rows are read (`Users.Email = owner@local.invalid`), and only for this app's own
local owner.

## Prices

`Features/ModelPricing.cs` holds the list prices (Claude, OpenAI, Google,
Bedrock), per million tokens, split input/output; when only a total is known the
two are averaged. A model id matches the longest known name it contains. On the
Prices page you can set your own price per model (an Azure deployment name, a
negotiated rate); yours win. Unpriced models count as $0 and are called out.

## Run

```powershell
./start.ps1 -Local      # or: bash start.sh --local
```

Tests: `dotnet test backend/AiUsage.sln`. Frontend: `npx tsc -b --noEmit`,
`npx eslint .`, `npx vite build` in `frontend/`. This app makes no AI calls itself.
