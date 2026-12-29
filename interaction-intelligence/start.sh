#!/usr/bin/env bash
# Start Interaction Intelligence: the backend (Development, http://localhost:5340) and the
# frontend dev server (http://localhost:5290). Ctrl+C stops both.
#
#   bash start.sh               normal sign-in
#   bash start.sh --local       local mode: no sign-in, this computer only
#   bash start.sh --no-install  don't run npm install
set -euo pipefail
cd "$(dirname "$0")"
BE="backend/InteractionIntel.Api"
LOCAL=0
INSTALL=1
for arg in "$@"; do
  case "$arg" in
    --local) LOCAL=1 ;;
    --no-install) INSTALL=0 ;;
    -h|--help) sed -n '2,8p' "$0"; exit 0 ;;
    *) echo "unknown option: $arg" >&2; exit 2 ;;
  esac
done

if [ ! -f "$BE/appsettings.json" ]; then
  cp "$BE/appsettings.example.json" "$BE/appsettings.json"
  echo "Created $BE/appsettings.json from the example - put your AI keys there."
fi
# Install on first run, and again when package.json changed since (a regenerated app).
if [ "$INSTALL" = 1 ] && { [ ! -f frontend/node_modules/.package-lock.json ] ||
     [ frontend/package.json -nt frontend/node_modules/.package-lock.json ]; }; then
  (cd frontend && npm install)
fi

export ASPNETCORE_ENVIRONMENT=Development
if [ "$LOCAL" = 1 ]; then export LocalMode__Enabled=true; fi

# Job control gives the backend its own process group, so the whole tree
# (dotnet run and the app it starts) can be stopped together.
set -m
dotnet run --project "$BE" --launch-profile InteractionIntel.Api &
BACKEND=$!
cleanup() { kill -TERM -- "-$BACKEND" 2>/dev/null || kill -TERM "$BACKEND" 2>/dev/null || true; }
trap cleanup EXIT INT TERM
(cd frontend && npm run dev)
