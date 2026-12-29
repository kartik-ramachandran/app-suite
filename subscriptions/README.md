# Subscriptions

Find the recurring charges in your bank statements, see what they cost a month
and a year, and decide which you still use. An Atrium app: React 19 + Vite
frontend on **5310**, .NET 10 API on **5360**, its own SQLite database.

## What it does

- **Statement upload** (CSV, XLSX or PDF, up to 10 MB). The statement is read in
  memory and thrown away; only the subscriptions you choose to keep, with their
  charge dates and amounts, are saved. Columns, date order (day/month or
  month/day), signed or debit/credit amounts and currencies are detected; when
  a guess is shaky you pick the columns and read the file again. XLSX and PDF
  use the same readers as Atrium's Prism app (OpenXML, PdfPig).
- **Deterministic detection.** Whether something is a subscription is decided
  by dates and amounts, never by a model: charges are grouped by merchant and
  currency, and the gaps are matched to weekly, fortnightly, monthly, quarterly
  or yearly cadences (three charges, or two for yearly). Two plans from one
  merchant are split by price. Overlapping statements never duplicate charges.
- **Flags**: price went up (over 5% in the last 90 days), not reviewed in 90
  days, an expected charge a week late (cancelled?), and a second service of the
  same kind (two music services).
- **Review**: keep, cancelled it (history kept), or remind me in 30 days.
- **Totals** per currency, monthly and yearly, by category. Currencies are never added together.
- **Optional AI**: tidy merchant names ("AMZN MKTP" → "Amazon Marketplace").
  Without an AI provider everything else works and the button says AI isn't set up.

## Shared with other Atrium apps

- Writes **AtriumUpcoming** (Atrium's contract for dated items) in its own
  database: each active subscription's next expected charge, and for yearly ones
  a heads-up 14 days before the renewal. Rows are rewritten whenever the
  subscription changes and on every start. `Source` is `subscriptions`,
  `ItemId` the subscription id (`<id>:renewal` for the notice), `Route` `/`.
- Tax Pack reads its `Subscriptions` and `SubscriptionCharges` tables read-only.
- AI calls are recorded in `PromptTraces` (tokens, model, provider) for AI Usage.

## Run

Under Atrium it runs in local mode (no sign-in). On its own:

```powershell
./start.ps1 -Local      # or: bash start.sh --local
```

Tests: `dotnet test backend/Subscriptions.sln`. Frontend checks:
`npx tsc -b --noEmit`, `npx eslint .`, `npx vite build` in `frontend/`.

## AI providers

Set any of `Anthropic__ApiKey` (Claude), `AzureOpenAI__Endpoint` +
`AzureOpenAI__ApiKey` (+ `AzureOpenAI__DeploymentName`), `OpenAI__ApiKey`, or
`Ollama__Enabled=true` (a local model). `AI__PreferredProvider` picks one when
several are set. Atrium passes these from its settings.
