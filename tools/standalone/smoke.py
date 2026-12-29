"""Boot smoke test for a built standalone backend (used by build_all.py --smoke).

Starts the built .dll on a free loopback port in Development with local mode on
and a throw-away SQLite database, then checks that

  * it comes up (Development validates every DI registration on build),
  * it hands out a local session, and /api/auth/me accepts it,
  * a JWT in the query string is refused, a stream ticket works exactly once,
  * the baseline security headers are sent,
  * every GET without parameters answers below 500,
  * the log has no error, critical, schema or DI message,
  * every raw table the app declares exists.

With `seed_db`, it starts on a copy of that database (made by an older version
of the app) and also checks no table, column or row went missing.

AI keys and outbound proxies are blanked in the child's environment. The process
is always stopped; only the one started here is touched.
"""
from __future__ import annotations

import json
import os
import re
import shutil
import socket
import sqlite3
import subprocess
import time
import urllib.error
import urllib.request
from pathlib import Path

START_TIMEOUT = 90
# GETs that never end (server-sent events), or whose job is to call a third party.
SKIP_PATHS = re.compile(r"/stream\b|/events\b|/google/|/microsoft/")
# 503 from an AI endpoint means "no provider configured", which is the case here.
OK_5XX = {503}
BAD_LOG = re.compile(r"^(?:fail|crit): |^\[FATAL\]|no such (?:table|column)|SQLite Error|Unable to resolve service"
                     r"|Some services are not able to be constructed|Schema: could not", re.M)


def free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def request(url: str, method: str = "GET", headers: dict | None = None, timeout: float = 30) -> tuple[int, dict, bytes]:
    req = urllib.request.Request(url, method=method, headers=headers or {}, data=b"" if method == "POST" else None)
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        with opener.open(req, timeout=timeout) as r:
            return r.status, dict(r.headers), r.read(4_000_000)
    except urllib.error.HTTPError as e:
        return e.code, dict(e.headers), e.read()


def db_shape(path: Path) -> dict[str, tuple[set[str], int]]:
    """table -> (columns, row count)."""
    con = sqlite3.connect(path)
    try:
        names = [r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'")]
        return {n: ({c[1] for c in con.execute(f'PRAGMA table_info("{n}")')},
                    con.execute(f'SELECT COUNT(*) FROM "{n}"').fetchone()[0]) for n in names}
    finally:
        con.close()


def lost(before: dict, after: dict) -> list[str]:
    """What an upgrade dropped: tables, columns, or rows."""
    out = []
    for t, (cols, rows) in before.items():
        if t not in after:
            out.append(f"table {t} is gone")
            continue
        if cols - after[t][0]:
            out.append(f"{t}: columns gone: {sorted(cols - after[t][0])}")
        if after[t][1] < rows:
            out.append(f"{t}: {rows} rows before, {after[t][1]} after")
    return out


def raw_tables(proj: Path) -> set[str]:
    f = proj / "Data" / "SchemaStatements.cs"
    return set(re.findall(r'\bTable\("(\w+)"', f.read_text(encoding="utf-8"))) if f.is_file() else set()


def get_paths(swagger: dict) -> list[str]:
    """GET routes callable with no path parameter and no required query parameter."""
    out = []
    for path, ops in swagger.get("paths", {}).items():
        op = ops.get("get")
        if op is None or "{" in path or SKIP_PATHS.search(path):
            continue
        if any(p.get("required") for p in op.get("parameters", [])):
            continue
        out.append(path)
    return sorted(out)


def smoke(slug: str, proj: Path, dll: Path, work: Path, seed_db: Path | None = None) -> dict:
    errors: list[str] = []
    shutil.rmtree(work, ignore_errors=True)
    work.mkdir(parents=True)
    db = work / "smoke.db"
    before = None
    if seed_db:
        shutil.copyfile(seed_db, db)
        before = db_shape(db)
    port = free_port()
    base = f"http://127.0.0.1:{port}"
    drop = re.compile(r"^(?:Anthropic|AzureOpenAI|OpenAI|AWS|Ollama|Jwt|Secrets|ConnectionStrings)__|^AWS_|_proxy$", re.I)
    env = {k: v for k, v in os.environ.items() if not drop.search(k)}
    env.update({
        "ASPNETCORE_ENVIRONMENT": "Development", "DOTNET_ENVIRONMENT": "Development",
        "ASPNETCORE_URLS": base, "LocalMode__Enabled": "true", "APP_DATA_DIR": str(work),
        "ConnectionStrings__DefaultConnection": f"Data Source={db}",
        "Logging__Console__FormatterName": "simple", "DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION": "0",
        "NO_COLOR": "1",
    })
    log = work / "server.log"
    called: dict[str, int] = {}
    flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
    with open(log, "w", encoding="utf-8", errors="ignore") as f:
        proc = subprocess.Popen(["dotnet", str(dll)], cwd=work, env=env, stdout=f, stderr=subprocess.STDOUT,
                                stdin=subprocess.DEVNULL, creationflags=flags)
        try:
            deadline = time.time() + START_TIMEOUT
            while True:
                if proc.poll() is not None:
                    errors.append(f"exited during startup with code {proc.returncode}")
                    break
                try:
                    status, _, body = request(f"{base}/api/auth/mode", timeout=5)
                    if status == 200 and json.loads(body).get("localMode") is True:
                        break
                    errors.append(f"/api/auth/mode answered {status}: {body[:200]!r}")
                    break
                except (urllib.error.URLError, OSError):
                    if time.time() > deadline:
                        errors.append(f"did not answer within {START_TIMEOUT}s")
                        break
                    time.sleep(0.4)
            if not errors:
                called = _probe(base, errors)
        finally:
            if proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(15)
                except subprocess.TimeoutExpired:
                    proc.kill()
                    proc.wait(15)
    text = log.read_text(encoding="utf-8", errors="ignore")
    lines = text.splitlines()
    for i, line in enumerate(lines):
        if BAD_LOG.search(line):
            errors.append("log: " + " ".join(x.strip() for x in lines[i:i + 2])[:300])
    if db.is_file():
        after = db_shape(db)
        missing = raw_tables(proj) - set(after)
        if missing:
            errors.append(f"raw tables not created: {sorted(missing)}")
        if before is not None:
            errors += lost(before, after)
    return {"ok": not errors, "errors": list(dict.fromkeys(errors)), "gets": called, "log": str(log)}


def _probe(base: str, errors: list[str]) -> dict[str, int]:
    status, _, body = request(f"{base}/api/auth/local-session", "POST", {"X-Local-Session": "1"})
    if status != 200:
        errors.append(f"local-session answered {status}: {body[:200]!r}")
        return {}
    jwt = json.loads(body)["token"]
    auth = {"Authorization": f"Bearer {jwt}"}

    status, headers, _ = request(f"{base}/api/auth/me", headers=auth)
    if status != 200:
        errors.append(f"/api/auth/me answered {status} with a fresh session")
    low = {k.lower(): v for k, v in headers.items()}
    for h, want in {"x-content-type-options": "nosniff", "x-frame-options": "DENY"}.items():
        if low.get(h) != want:
            errors.append(f"response header {h} missing")
    # Only a header may carry the JWT; a stream ticket works, once.
    if request(f"{base}/api/auth/me?access_token={jwt}")[0] not in (401, 403):
        errors.append("a JWT in the query string (?access_token=) was accepted")
    status, _, body = request(f"{base}/api/auth/stream-ticket", "POST", auth)
    if status != 200:
        errors.append(f"stream-ticket answered {status}")
    else:
        ticket = json.loads(body)["ticket"]
        first = request(f"{base}/api/auth/me?ticket={ticket}")[0]
        again = request(f"{base}/api/auth/me?ticket={ticket}")[0]
        if first != 200 or again not in (401, 403):
            errors.append(f"stream ticket: first use {first} (want 200), second use {again} (want 401)")

    status, _, body = request(f"{base}/swagger/v1/swagger.json", headers=auth)
    if status != 200:
        errors.append(f"swagger.json answered {status}")
        return {}
    called: dict[str, int] = {}
    for path in get_paths(json.loads(body)):
        try:
            called[path] = request(base + path, headers=auth)[0]
        except (OSError, urllib.error.URLError) as e:
            called[path] = 0
            errors.append(f"GET {path}: {e}")
            continue
        if called[path] >= 500 and called[path] not in OK_5XX:
            errors.append(f"GET {path} answered {called[path]}")
    if not any(s == 200 for p, s in called.items() if not p.startswith("/api/auth/")):
        errors.append(f"no authenticated GET answered 200: {called}")
    return called
