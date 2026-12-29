#!/usr/bin/env python3
"""
Add local mode (no sign-in, this machine's own pages only) to a standalone app.

Usage:  python tools/standalone/local_mode.py <app-folder> [<app-folder> ...]
        (extract.py also calls apply() on every app it generates)

Backend
  • Middleware/LocalMode.cs: the guard (refuses to start on a public address;
    403s any request that isn't loopback with a localhost Host/Origin of this
    app and no proxy headers; local-session needs X-Local-Session: 1) +
    /api/auth/mode and /api/auth/local-session for the password-less owner.
  • Program.cs: app.UseLocalModeGuard() straight after builder.Build().
  • appsettings.example.json: LocalMode { Enabled: false, OwnerName: "" }.
Frontend
  • services/localMode.ts: detects local mode and fetches the owner session.
  • main.tsx: waits for that before the first render, so route guards see a token.
  • api.ts: in local mode a dead session is renewed instead of bouncing to /signin.
  • App.tsx: /signin redirects home in local mode.
  • Sign-out button hidden in local mode (there is nothing to sign out of).

Idempotent.
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

HERE = Path(__file__).parent
TEMPLATES = HERE / "templates"


class ApplyError(RuntimeError):
    pass


def read(p: Path) -> str:
    return p.read_text(encoding="utf-8", errors="ignore")


def write(p: Path, s: str) -> None:
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(s, encoding="utf-8")


def find_project(app_dir: Path) -> Path:
    projs = sorted((app_dir / "backend").glob("*/*.csproj"))
    if not projs:
        raise ApplyError(f"no backend project under {app_dir}")
    return projs[0].parent


def frontend_ports(app_dir: Path) -> list[int]:
    """The Vite dev-server port(s) from frontend/vite.config.*: the guard accepts that origin."""
    ports: list[int] = []
    for cfg in sorted((app_dir / "frontend").glob("vite.config.*")):
        m = re.search(r"\bserver\s*:\s*\{[^}]*?\bport\s*:\s*(\d+)", read(cfg), re.S)
        if m and int(m.group(1)) not in ports:
            ports.append(int(m.group(1)))
    return ports


# ─────────────────────────────── backend ───────────────────────────────

def backend(app_dir: Path, warnings: list[str]) -> None:
    proj = find_project(app_dir)
    ns = proj.name
    ctx_file = next((p for p in (proj / "Data").glob("*.cs")
                     if re.search(r"class \w+\s*:\s*DbContext", read(p))), None)
    if ctx_file is None:
        raise ApplyError("no DbContext found")
    ctx = re.search(r"class (\w+)\s*:\s*DbContext", read(ctx_file)).group(1)

    user = read(proj / "Models" / "User.cs")
    extra = ""
    # The parent's User has a unique ReferralCode; give the owner one so the
    # unique index never collides with a real user's blank code.
    if re.search(r"\bReferralCode\b", user):
        extra += '                ReferralCode = "LOCAL-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),\n'

    text = (read(TEMPLATES / "LocalMode.cs")
            .replace("__NS__", ns).replace("__CTX__", ctx).replace("__EXTRA_USER_FIELDS__", extra)
            .replace("__FRONTEND_PORTS__", ", ".join(str(p) for p in frontend_ports(app_dir))))
    if not frontend_ports(app_dir):
        warnings.append("frontend/vite.config: no server.port found; the Vite dev origin must then be listed "
                        "in LocalMode:AllowedOrigins or the dev frontend is refused in local mode")
    write(proj / "Middleware" / "LocalMode.cs", text)

    p = proj / "Program.cs"
    s = read(p)
    if "UseLocalModeGuard" not in s:
        s, n = re.subn(r"(\nvar app = builder\.Build\(\);\r?\n)",
                       r"\1\n// Local mode (no sign-in) is loopback-only; this guard enforces it. No-op when off.\napp.UseLocalModeGuard();\n",
                       s, count=1)
        if n == 0:
            raise ApplyError("Program.cs: 'var app = builder.Build();' not found")
        if f"using {ns}.Middleware;" not in s:
            s = f"using {ns}.Middleware;\n" + s
        write(p, s)

    # The guard must see the real client address; dev launch profiles bind
    # localhost already. Example config documents the switch, off by default.
    ex = proj / "appsettings.example.json"
    data = json.loads(read(ex)) if ex.is_file() else {}
    lm = data.get("LocalMode") if isinstance(data.get("LocalMode"), dict) else {}
    data["LocalMode"] = {"Enabled": bool(lm.get("Enabled", False)), "OwnerName": lm.get("OwnerName", "")}
    write(ex, json.dumps(data, indent=2) + "\n")


# ─────────────────────────────── frontend ──────────────────────────────

def frontend(app_dir: Path, warnings: list[str]) -> None:
    src = app_dir / "frontend" / "src"
    write(src / "services" / "localMode.ts", read(TEMPLATES / "localMode.ts"))

    # main.tsx: render only after local mode is resolved.
    p = src / "main.tsx"
    s = read(p)
    if "bootstrapLocalMode" not in s:
        m = re.search(r"\ncreateRoot\(document\.getElementById\('root'\)!\)\.render\(", s)
        if not m:
            raise ApplyError("main.tsx: createRoot(...).render( not found")
        # Find the end of the render(...) call.
        depth, k = 0, m.end() - 1
        while k < len(s):
            depth += {"(": 1, ")": -1}.get(s[k], 0)
            if depth == 0:
                break
            k += 1
        call = s[m.start() + 1:k + 1]
        body = "\n".join("  " + line if line.strip() else line for line in call.splitlines())
        s = (s[:m.start()]
             + "\n\n// Local mode (no sign-in): get the owner session before the first render so\n"
             + "// the route guards see it. Does nothing when local mode is off.\n"
             + "void bootstrapLocalMode().finally(() => {\n" + body + "\n})"
             + s[k + 1:])
        s = re.sub(r"(import App from '\./App(?:\.tsx)?'\r?\n)",
                   r"\1import { bootstrapLocalMode } from './services/localMode'\n", s, count=1)
        if "bootstrapLocalMode } from" not in s:
            raise ApplyError("main.tsx: App import not found")
        write(p, s)

    # api.ts: in local mode, a dead session is renewed rather than sent to /signin.
    # Apps whose pages call fetch() directly have no api.ts; the owner token stored
    # at startup (bootstrapLocalMode) is what their fetch calls read.
    p = src / "services" / "api.ts"
    s = read(p) if p.is_file() else ""
    if s and "isLocalMode" not in s:
        # Matches  window.location.href = '/signin'  and  = `/signin?next=${...}`  (any quote).
        redirect = re.compile(r"window\.location\.href\s*=\s*((['\"`])/signin(?:(?!\2).)*\2)")
        s, n_before = redirect.subn(r"goToSignIn(\1)", s)
        if n_before == 0:
            raise ApplyError("api.ts: no /signin redirect found")
        helper = (
            "\n// In local mode there is no sign-in page: renew the owner session instead.\n"
            "function goToSignIn(target: string = '/signin') {\n"
            "  if (isLocalMode()) {\n"
            "    void startLocalSession().then(ok => { if (ok) window.location.reload() })\n"
            "    return\n"
            "  }\n"
            "  window.location.href = target\n"
            "}\n"
        )
        imp = "import { isLocalMode, startLocalSession } from './localMode'\n"
        m = list(re.finditer(r"^import[^\n]*\n", s, re.M))
        at = m[-1].end() if m else 0
        s = s[:at] + imp + helper + s[at:]
        write(p, s)

    # App.tsx: /signin goes home in local mode.
    p = src / "App.tsx"
    s = read(p)
    if "isLocalMode" not in s:
        m = re.search(r'<Route path="/signin" element=\{<(\w+) />\} />', s)
        if not m:
            raise ApplyError("App.tsx: /signin route not found")
        comp = m.group(1)
        home = re.search(r'<Route path="\*" element=\{<Navigate to="([^"]+)"', s)
        home_path = home.group(1) if home else "/"
        s = s.replace(m.group(0),
                      f'<Route path="/signin" element={{isLocalMode() ? <Navigate to="{home_path}" replace /> : <{comp} />}} />')
        imports = list(re.finditer(r"^import[^\n]*\n", s, re.M))
        s = s[:imports[-1].end()] + "import { isLocalMode } from './services/localMode'\n" + s[imports[-1].end():]
        if "Navigate" not in s.split("\n", 3)[0] and not re.search(r"import \{[^}]*\bNavigate\b[^}]*\} from 'react-router-dom'", s):
            raise ApplyError("App.tsx: Navigate not imported")
        write(p, s)

    # Shell: hide sign-out in local mode.
    shells = [p for p in (src / "components" / "AppShell.tsx", src / "components" / "Layout.tsx") if p.is_file()]
    if not shells:
        warnings.append("no AppShell.tsx/Layout.tsx: sign-out button not hidden in local mode")
    for shell in shells:
        s = read(shell)
        if "isLocalMode" in s:
            continue
        m = re.search(r'\n(\s*)<button className="tm-signout"[^>]*>.*?</button>', s, re.S)
        if not m:
            warnings.append(f"{shell.name}: no tm-signout button found; sign-out is not hidden in local mode")
            continue
        ind = m.group(1)
        btn = m.group(0).lstrip("\n")
        s = s.replace(m.group(0), f"\n{ind}{{!isLocalMode() && (\n{ind}  " + btn.strip() + f"\n{ind})}}", 1)
        imports = list(re.finditer(r"^import[^\n]*\n", s, re.M))
        s = s[:imports[-1].end()] + "import { isLocalMode } from '../services/localMode'\n" + s[imports[-1].end():]
        write(shell, s)


# ──────────────────────────────── readme ───────────────────────────────

README = """
## Local mode (no sign-in)

For running this app on your own machine with your own AI keys.
{start}From `backend/{ns}` (the launch profile listens on http://localhost:{port}):

```powershell
# Windows PowerShell
$env:LocalMode__Enabled = "true"; dotnet run
```

```bash
# macOS / Linux
LocalMode__Enabled=true dotnet run
```

The app opens straight in — no account, no password. One owner account is
created on first use (`LocalMode:OwnerName` sets its display name).

What `Middleware/LocalMode.cs` enforces, in code, when local mode is on:

- the app **refuses to start** if it listens on anything except
  localhost / 127.0.0.1 / ::1;
- every request gets **403** unless it comes from this machine (loopback),
  its `Host` header is `localhost` / `127.0.0.1` / `[::1]` with one of this
  app's own ports (this stops DNS-rebinding pages), it carries no proxy
  header (`X-Forwarded-*`, `Forwarded`, `X-Real-IP`, `Via`, …), and any
  `Origin` it sends is this app's own localhost origin (its backend port or
  Vite dev port);
- the owner session (`POST /api/auth/local-session`) also needs the header
  `X-Local-Session: 1`, which a cross-site form or script can't send.

So a website you visit can't reach the app or take its session, and ordinary
reverse proxies and tunnels (ngrok, cloudflared, nginx…) are refused because
they add forwarding headers. Not covered: other programs running as you on
this computer, or a tunnel that strips every forwarding header and rewrites
`Host` — don't put one in front of an app in local mode. The launcher's phone
access is a paired, HTTPS-only proxy built for this (see launcher/README.md).

Turn it off (the default) and sign-in works as normal. The owner account has
no password, so it can't be signed in to once local mode is off.
"""

LOCAL_MODE_SECTION = re.compile(r"## Local mode \(no sign-in\)\n.*?(?=\n## |\Z)", re.S)


def readme(app_dir: Path) -> None:
    p = app_dir / "README.md"
    if not p.is_file():
        return
    s = read(p)
    proj = find_project(app_dir)
    port = "5000"
    ls = next(proj.glob("Properties/launchSettings.json"), None)
    if ls:
        m = re.search(r"localhost:(\d+)", read(ls))
        port = m.group(1) if m else port
    start = ""
    if (app_dir / "start.ps1").is_file():
        start = ("Quickest: `./start.ps1 -Local` (PowerShell) or `bash start.sh --local`\n"
                 "starts backend and frontend together. By hand:\n")
    block = README.replace("{port}", port).replace("{ns}", proj.name).replace("{start}", start).strip()
    if LOCAL_MODE_SECTION.search(s):
        s = LOCAL_MODE_SECTION.sub(lambda _: block, s, count=1)
    else:
        marker = "## Build / verify"
        s = s.replace(marker, block + "\n\n" + marker, 1) if marker in s else s.rstrip("\n") + "\n\n" + block + "\n"
    write(p, s)


def apply(app_dir: Path) -> list[str]:
    """Adds/refreshes local mode. Raises ApplyError on hard failures; returns warnings."""
    app_dir = app_dir.resolve()
    warnings: list[str] = []
    backend(app_dir, warnings)
    frontend(app_dir, warnings)
    readme(app_dir)
    return warnings

def main() -> None:
    bad = 0
    for arg in sys.argv[1:]:
        try:
            for w in apply(Path(arg)):
                print(f"{Path(arg).name:28} warning — {w}")
            print(f"{Path(arg).name:28} local mode ok")
        except ApplyError as e:
            print(f"{Path(arg).name:28} FAILED — {e}")
            bad += 1
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
