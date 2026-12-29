# Tax Pack

Your year's receipts, bills and subscription charges as categorised totals to
hand to your accountant. An Atrium app: React 19 + Vite frontend on **5311**,
.NET 10 API on **5361**, its own SQLite database.

> This is a summary of your records, not tax advice.

## Where the records come from

Every Atrium app keeps its own database at `<Atrium data>/<app>/app.db`; this
app's folder is `APP_DATA_DIR`, so the others sit next to it. They are opened
**read-only** (`Mode=ReadOnly`) and never written:

| Source | App | Tables and columns read |
|---|---|---|
| Receipts | `money-manager` | `Receipts`: Id, UserId, Merchant, PurchaseDate, Currency, Total, Category |
| Bills | `money-manager` | `Bills`: Id, UserId, Biller, DueDate, Currency, Amount, Category |
| Subscription charges | `subscriptions` | `SubscriptionCharges` (Id, UserId, SubscriptionId, ChargeDate, Amount, Currency) joined to `Subscriptions` (Name, Category) |
| Entered here | `tax-pack` | `TaxPackManualItems` (cash, one-off invoices) |

Only the other app's local owner's rows (`Users.Email = owner@local.invalid`)
are read, and only for this app's own local owner, so outside Atrium's local
mode each user sees just what they entered here. A missing database, table or
column means "that app isn't set up": the page says so and still works.

## What it does

- **Tax year** presets (New Zealand 1 April, Australia 1 July, UK 6 April, US
  calendar year) or any other start date.
- **Per-source counts**: found and included for each source.
- **Duplicates across sources** (same day, amount, currency and merchant, e.g. a
  Netflix receipt and the Netflix charge) count once; a receipt wins over a bill,
  a bill over a subscription charge.
- **Totals per currency** (never added across currencies), by category, with a
  deductible / business subtotal.
- **Editable categories**: rename, add, remove, mark deductible, map each
  source's own categories, and re-file any single item.
- **CSV**, a **PDF summary** (rendered by Edge or Chrome on this computer, as in
  PDF Services: sanitised, no network, JavaScript off) and **Print**.
- **Optional AI note** on which kinds of spending commonly matter for tax in the
  chosen country; clearly labelled general information. Without AI it says AI
  isn't set up; everything else works.

## Run

```powershell
./start.ps1 -Local      # or: bash start.sh --local
```

Tests: `dotnet test backend/TaxPack.sln`. Frontend: `npx tsc -b --noEmit`,
`npx eslint .`, `npx vite build` in `frontend/`. AI providers are configured as
in the other Atrium apps (`Anthropic__ApiKey`, `AzureOpenAI__*`, `OpenAI__ApiKey`,
`Ollama__Enabled`). `Tools__Browser__Path` points the PDF renderer at a browser.
