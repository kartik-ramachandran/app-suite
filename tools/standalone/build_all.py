#!/usr/bin/env python3
"""
Compile-check standalone apps: dotnet build, npm install (if needed), tsc -b,
vite build. Writes a matrix to tools/standalone/build-matrix.json and prints
the first errors per failing step.

Usage: python tools/standalone/build_all.py [slug ...]     (default: every app in manifest.json + the
                                                          hand-built / non-generated apps)
       python tools/standalone/build_all.py --be-only slug ...
       python tools/standalone/build_all.py --fe-only slug ...
       python tools/standalone/build_all.py --root DIR [slug ...]   (apps under DIR, e.g. extract.py --out DIR)
       ... --smoke              also boot each generated backend and probe it (smoke.py)
       ... --check-security     also scan each generated app for known flaws (security_check.py)
       ... --node-modules DIR   type-check against this node_modules instead of installing one per app
                                (tsc only, no vite build)

Exit code 1 when any app fails a step, or is in the manifest but missing on disk.
"""
from __future__ import annotations

import json
import os
import re
import subprocess
import sys
import threading
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import security_check  # noqa: E402
from extract import outdated_packages  # noqa: E402
import smoke as smoke_test  # noqa: E402

REPO = Path(__file__).resolve().parents[2]
HERE = Path(__file__).parent
HAND_BUILT = ["travel-manager", "wardrobe-manager", "inkreel", "pdf-services", "signature-studio"]
ROOT = REPO
TMP = Path(os.environ.get("LOCALAPPDATA", str(REPO))) / "Temp" / "standalone-builds"
TMP.mkdir(parents=True, exist_ok=True)
SHELL = os.name == "nt"
# Booting is quick but noisy on memory: two at a time, whatever the build does.
SMOKE_SLOTS = threading.Semaphore(2)


def run(cmd: list[str], cwd: Path, log: Path, timeout: int = 900) -> int:
    with open(log, "w", encoding="utf-8", errors="ignore") as f:
        try:
            p = subprocess.run(cmd, cwd=cwd, stdout=f, stderr=subprocess.STDOUT, shell=SHELL, timeout=timeout)
            return p.returncode
        except subprocess.TimeoutExpired:
            f.write("\nTIMEOUT\n")
            return 124


def dotnet_errors(log: Path) -> list[str]:
    errs = set()
    for line in log.read_text(encoding="utf-8", errors="ignore").splitlines():
        if ": error " in line:
            line = re.sub(r"\s*\[[^\]]+\]\s*$", "", line)
            line = re.sub(r"^.*?\\(Controllers|Services|Models|Data|Middleware|PdfTools|Licensing|Program\.cs)", r"\1", line)
            errs.add(line.strip())
    return sorted(errs)


def ts_errors(log: Path) -> list[str]:
    return [l.strip() for l in log.read_text(encoding="utf-8", errors="ignore").splitlines() if "error TS" in l]


def build_backend(slug: str) -> dict:
    be = ROOT / slug / "backend"
    projs = [p for p in be.glob("*/*.csproj")]
    if not projs:
        return {"ok": False, "errors": ["no .csproj"]}
    log = TMP / f"{slug}-dotnet.txt"
    # -o to a temp dir: avoids MSB3021 when another process holds bin/.
    out = TMP / f"{slug}-bin"
    code = run(["dotnet", "build", str(projs[0]), "-v", "q", "--nologo", "-o", str(out)], be, log)
    errs = dotnet_errors(log)
    return {"ok": code == 0 and not errs, "errors": errs, "exit": code}


def smoke_backend(slug: str) -> dict:
    proj = next((ROOT / slug / "backend").glob("*/*.csproj")).parent
    dll = TMP / f"{slug}-bin" / f"{proj.name}.dll"
    if not dll.is_file():
        return {"ok": False, "errors": [f"{dll} not found: build the backend first"]}
    with SMOKE_SLOTS:
        return smoke_test.smoke(slug, proj, dll, TMP / f"{slug}-smoke")


def typecheck(slug: str, node_modules: Path) -> dict:
    """tsc against a shared node_modules: the app's folder gets no install."""
    fe = ROOT / slug / "frontend"
    link = fe / "node_modules"
    if link.exists():
        return {"ok": False, "errors": [f"{link} exists: run without --node-modules"]}
    if os.name == "nt":
        import _winapi
        _winapi.CreateJunction(str(node_modules), str(link))
    else:
        link.symlink_to(node_modules, target_is_directory=True)
    try:
        log = TMP / f"{slug}-tsc.txt"
        code = run(["npx", "tsc", "-p", "tsconfig.app.json", "--noEmit", "--incremental", "false"], fe, log)
        errs = ts_errors(log)
        return {"ok": code == 0 and not errs, "errors": errs or ([f"tsc exit {code}"] if code else []), "step": "tsc"}
    finally:
        os.rmdir(link) if os.name == "nt" else link.unlink()      # the link only, never its target


def build_frontend(slug: str) -> dict:
    fe = ROOT / slug / "frontend"
    if not (fe / "package.json").is_file():
        return {"ok": False, "errors": ["no package.json"]}
    if not (fe / "node_modules" / ".bin").is_dir() or outdated_packages(fe):
        code = run(["npm", "install", "--no-audit", "--no-fund"], fe, TMP / f"{slug}-npm.txt", timeout=1200)
        if code != 0:
            return {"ok": False, "errors": ["npm install failed"], "step": "npm"}
    log = TMP / f"{slug}-tsc.txt"
    code = run(["npx", "tsc", "-b"], fe, log)
    errs = ts_errors(log)
    if code != 0 or errs:
        return {"ok": False, "errors": errs or [f"tsc exit {code}"], "step": "tsc"}
    log = TMP / f"{slug}-vite.txt"
    code = run(["npx", "vite", "build"], fe, log)
    if code != 0:
        tail = log.read_text(encoding="utf-8", errors="ignore").splitlines()[-15:]
        return {"ok": False, "errors": tail, "step": "vite"}
    return {"ok": True, "errors": []}


def main() -> int:
    global ROOT
    args = sys.argv[1:]
    if "--root" in args:
        i = args.index("--root")
        ROOT = Path(args[i + 1]).resolve()
        del args[i:i + 2]
    shared_nm = None
    if "--node-modules" in args:
        i = args.index("--node-modules")
        shared_nm = Path(args[i + 1]).resolve()
        del args[i:i + 2]
    do_smoke = "--smoke" in args
    do_security = "--check-security" in args
    be_only = "--be-only" in args
    fe_only = "--fe-only" in args
    unknown = [a for a in args if a.startswith("--") and a not in ("--be-only", "--fe-only", "--smoke", "--check-security")]
    if unknown:
        print(f"unknown option(s): {' '.join(unknown)}", file=sys.stderr)
        return 2
    args = [a for a in args if not a.startswith("--")]
    manifest = json.loads((HERE / "manifest.json").read_text(encoding="utf-8"))
    generated = [a["slug"] for a in manifest["apps"]]
    slugs = args or [s for s in HAND_BUILT if (ROOT / s).is_dir()] + generated
    failed = 0
    absent = [s for s in slugs if not (ROOT / s).is_dir()]
    for s in absent:
        print(f"{s:28} MISSING: no folder under {ROOT}")
    failed += len(absent)
    slugs = [s for s in slugs if s not in absent]

    matrix_path = HERE / "build-matrix.json"
    matrix = json.loads(matrix_path.read_text(encoding="utf-8")) if matrix_path.exists() and ROOT == REPO else {}

    def one(slug: str) -> tuple[str, dict]:
        r = {}
        if not fe_only:
            r["backend"] = build_backend(slug)
        if not be_only:
            r["frontend"] = typecheck(slug, shared_nm) if shared_nm else build_frontend(slug)
        if do_smoke and slug in generated and r.get("backend", {}).get("ok", fe_only):
            r["smoke"] = smoke_backend(slug)
        if do_security and slug in generated:
            hits = security_check.scan_app(ROOT / slug)
            r["security"] = {"ok": not hits, "errors": hits}
        return slug, r

    # Backends in parallel are safe (separate -o dirs); 4 at a time keeps memory sane.
    with ThreadPoolExecutor(max_workers=4) as pool:
        for slug, r in pool.map(one, slugs):
            prev = matrix.get(slug, {})
            prev.update(r)
            matrix[slug] = prev
            be = prev.get("backend", {}); fe = prev.get("frontend", {})
            status = lambda x: "—" if not x else ("ok" if x.get("ok") else f"FAIL({len(x.get('errors', []))})")
            print(f"{slug:28} backend={status(be):10} frontend={status(fe):10} smoke={status(r.get('smoke')):10} "
                  f"security={status(r.get('security'))}", flush=True)
            if any(not x.get("ok") for x in r.values()):
                failed += 1
            for part, tag in (("smoke", "RUN"), ("security", "SEC")):
                for e in (r.get(part, {}).get("errors") or [])[:12]:
                    print(f"    {tag} {e[:300]}")
            for e in (r.get("backend", {}).get("errors") or [])[:8]:
                print(f"    BE  {e[:220]}")
            for e in (r.get("frontend", {}).get("errors") or [])[:8]:
                print(f"    FE  {e[:220]}")
    if ROOT == REPO:
        matrix_path.write_text(json.dumps(matrix, indent=1), encoding="utf-8")
    print(f"\n{len(slugs) - (failed - len(absent))} of {len(slugs) + len(absent)} app(s) passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
