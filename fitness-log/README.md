# Fitness Log

An Atrium app: its own React 19 + Vite frontend and .NET 10 backend with its own SQLite database, on ports **5316** (frontend) and **5366** (backend).

Log workouts — sets and reps, or a run, ride, walk or swim — and see estimated
one-rep maxes (Epley), pace, weekly volume and personal records over time, your
body-weight trend (7-day mean), and your Kitchen Manager meals beside each day's
training. A log, not advice. kg / km or lb / mi.

Routines, "repeat last workout", and your own exercises beside the built-in library.

## Running it

Atrium starts it for you (local mode, its own data folder). By hand:

```powershell
./start.ps1 -Local     # Windows: backend + Vite dev server, no sign-in, this computer only
bash start.sh --local  # macOS / Linux
```

or `cd backend/FitnessLog.Api` → `dotnet run` (Development, http://localhost:5366) and
`cd frontend` → `npm install` → `npm run dev` (http://localhost:5316, proxies `/api`).

Outside Development the backend refuses to start without `Jwt__Key`.

## Data

Atrium passes `APP_DATA_DIR` (this app's folder in Atrium's data folder) and
`ConnectionStrings__DefaultConnection=Data Source=<APP_DATA_DIR>/app.db`.
Users comes from the EF model (EnsureCreated + `Data/SchemaReconciler.cs`); the
app's own tables are raw SQL with `IF NOT EXISTS` (`Data/AppTables.cs`).

**Meals from Kitchen Manager.** The Food & activity page reads Kitchen Manager's
own database **read-only** from the sibling data folder
(`<data root>/kitchen-manager/app.db`, opened with `Mode=ReadOnly`, never written):
table `MealLog` (`UserId`, `LoggedDate`, `Calories`, `Protein`, `Carbs`, `Fat`),
matched through Kitchen Manager's `Users` row with the same email (in local mode
both apps' owner accounts). A missing database, table or column shows "Kitchen
Manager isn't set up yet" and the rest of the page works (`Features/KitchenMeals.cs`).

## AI providers

Fitness Log uses no AI.

## Security

Every controller is `[Authorize]`; every by-id read, update and delete is scoped
to the signed-in user (404 otherwise). Local mode is loopback-only
(`Middleware/LocalMode.cs`). Errors never echo exception text. Kitchen Manager's database is opened read-only with parameterised queries.

## Checks

```bash
cd backend && dotnet test FitnessLog.slnx
cd frontend && npx tsc -b --noEmit && npx eslint . && npx vitest run && npx vite build
python tools/standalone/security_check.py fitness-log
```
