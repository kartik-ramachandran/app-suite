#!/usr/bin/env python3
"""
Scan generated apps for flaws the parent app has already fixed.

Usage:  python tools/standalone/security_check.py [--root DIR] [slug ...]
        (default: every app in manifest.json, under the repo root)

Exit code 1 when anything is found, or an app is missing. Each rule is a grep
with just enough context to avoid false alarms; it proves the known bad patterns
are absent, not that an app is secure.
"""
from __future__ import annotations

import json
import os
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import cs_scan  # noqa: E402

REPO = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
SKIP_DIRS = {"node_modules", "bin", "obj", "dist", ".vs", "uploads", "App_Data"}
TEXT = {".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".css", ".json", ".html", ".md", ".ps1", ".sh", ".csproj", ".sln", ".txt"}
# User files, never generated: an operator's own keys belong there.
USER_FILES = re.compile(r"^(?:appsettings(?!\.example)[\w.]*\.json|\.env.*|package-lock\.json)$")


def line_of(s: str, at: int) -> int:
    return s.count("\n", 0, at) + 1


# ───────────────────────────── C# rules ────────────────────────────────

def access_token_in_query(code: str) -> list[tuple[int, str]]:
    return [(m.start(), "JWT accepted from the query string")
            for m in re.finditer(r'Query(?:\s*\[\s*|\.TryGetValue\(\s*)"access_token"', code)]


_OWNER = re.compile(r"\b(?:UserId|OwnerId|CreatedByUserId)\b|\buserId\b|GetCurrentUserId|GetUserId|IsInRole|CanEdit|CanAccess|IsOwner")


def unchecked_remove(code: str) -> list[tuple[int, str]]:
    """`x = ...Prompts.FindAsync(...)` whose x is Removed with no ownership test in between."""
    out = []
    for m in re.finditer(r"(\w+)\s*=\s*await\s+[\w.]*\bPrompts\s*\.\s*FindAsync\s*\([^;]*;", code):
        var = m.group(1)
        # The enclosing method, up to its end, is what follows until braces close.
        depth, k = 0, m.end()
        while k < len(code) and depth >= 0:
            depth += {"{": 1, "}": -1}.get(code[k], 0)
            k += 1
        rest = code[m.end():k]
        r = re.search(rf"\bRemove\s*\(\s*{re.escape(var)}\s*\)", rest)
        if r and not _OWNER.search(rest[:r.start()]):
            out.append((m.start(), f"prompt '{var}' loaded by id and removed without an ownership check"))
    return out


def known_proxies_cleared(code: str) -> list[tuple[int, str]]:
    return [(m.start(), "X-Forwarded-* trusted from anyone (known proxies/networks cleared)")
            for m in re.finditer(r"\bKnown(?:Proxies|Networks|IPNetworks)\s*\.\s*Clear\s*\(", code)]


def no_sandbox(code: str) -> list[tuple[int, str]]:
    out = []
    for m in re.finditer(r'"[^"\n]*--no-sandbox[^"\n]*"', code):
        before = code[max(0, m.start() - 400):m.start()]
        if not re.search(r"RunningAsRoot|IsRoot|geteuid|EffectiveUserId|Environment\.UserName", before):
            out.append((m.start(), "--no-sandbox without a root check"))
    return out


# ───────────────────────────── TSX rules ───────────────────────────────

_SAFE_HTML = re.compile(r"\b(?:sanitize\w*|DOMPurify|escapeHtml|escape\w*Html|purify)\b", re.I)


_REGEX_LITERAL = re.compile(r"/(?![/*])(?:\\.|\[(?:\\.|[^\]\\\n])*\]|[^/\\\[\n])+/[a-z]*(?=\s*[,).;])")


def _definition(code: str, name: str) -> str | None:
    """Source of a function or const declared in this file."""
    d = re.search(rf"(?m)^[ \t]*(?:export\s+)?(?:async\s+)?(?:function\s+{re.escape(name)}\b|(?:const|let)\s+{re.escape(name)}\s*(?::[^=\n]+)?=)", code)
    if not d:
        return None
    is_fn = "function" in d.group(0)
    depth, k, opened = 0, d.end(), False
    while k < len(code):
        c = code[k]
        rx = _REGEX_LITERAL.match(code, k) if c == "/" else None
        if code.startswith("//", k):
            k = code.find("\n", k)
            if k < 0:
                break
            continue
        if rx:                                # a regex literal may hold quotes and brackets
            k = rx.end()
            continue
        if c in "'\"`":                      # strings and templates (braces in them don't count)
            q, k = c, k + 1
            while k < len(code) and code[k] != q:
                k += 2 if code[k] == "\\" else 1
        elif c in "({[":
            depth += 1
            opened = opened or c == "{"
        elif c in ")}]":
            depth -= 1
            if depth == 0 and is_fn and opened and c == "}":
                return code[d.start():k + 1]
        elif depth <= 0 and not is_fn and (c == ";" or (
                c == "\n" and not re.match(r"\s*[.?:|&+]", code[k:k + 200])        # the next line goes on
                and not re.search(r"[=>(,+?:|&]\s*$", code[max(d.start(), k - 80):k]))):  # this line isn't done
            return code[d.start():k]
        k += 1
    return code[d.start():]


def _hand_rolled(code: str, name: str, depth: int = 3) -> bool:
    """Does `name` build its value with regex replaces, itself or through a
    function it calls, without escaping or sanitising on the way?"""
    body = _definition(code, name)
    if body is None or _SAFE_HTML.search(body):
        return False
    if re.search(r"\.replace(?:All)?\(\s*[/'\"`]", body):
        return True
    return depth > 0 and any(_hand_rolled(code, n, depth - 1)
                             for n in set(re.findall(r"\b([A-Za-z_]\w*)\s*\(", body)) - {name})


def unsafe_html(code: str) -> list[tuple[int, str]]:
    """dangerouslySetInnerHTML whose value comes from a home-made markdown/HTML
    function that neither escapes nor sanitises."""
    out = []
    for m in re.finditer(r"dangerouslySetInnerHTML\s*=\s*\{\{\s*__html\s*:\s*", code):
        depth, k = 0, m.end()
        while k < len(code) and not (code[k] == "}" and depth == 0):
            depth += {"{": 1, "(": 1, "}": -1, ")": -1}.get(code[k], 0)
            k += 1
        expr = code[m.end():k]
        if _SAFE_HTML.search(expr):
            continue
        for name in re.findall(r"\b([A-Za-z_]\w*)\b", expr):
            if _hand_rolled(code, name):
                out.append((m.start(), f"dangerouslySetInnerHTML fed by hand-rolled '{name}' that doesn't escape or sanitise"))
                break
    return out


# ───────────────────────────── any file ────────────────────────────────

_SECRET_SHAPES = [
    (r"sk-(?:ant-|proj-)?[A-Za-z0-9_-]{20,}", "API key"),
    (r"\bAKIA[0-9A-Z]{16}\b", "AWS access key"),
    (r"\bAIza[0-9A-Za-z_-]{35}\b", "Google API key"),
    (r"\bGOCSPX-[A-Za-z0-9_-]{20,}", "Google client secret"),
    (r"\bgh[pousr]_[A-Za-z0-9]{36,}\b", "GitHub token"),
    (r"AccountKey=[A-Za-z0-9+/=]{40,}", "Azure storage key"),
    (r"-----BEGIN (?:RSA |EC )?PRIVATE KEY-----\s*[A-Za-z0-9+/=]{20,}", "private key"),
    (r"\beyJ[A-Za-z0-9_-]{15,}\.eyJ[A-Za-z0-9_-]{15,}\.[A-Za-z0-9_-]{15,}", "JWT"),
]
_ASSIGNED = re.compile(
    r'(?i)\b(password|passwd|pwd|secret|api_?key|client_?secret|access_?key|master_?key|connection_?string)"?\s*[:=]\s*"([^"\n]{6,})"')
_PLACEHOLDER = re.compile(r"[<>{}$\s]|\.\.\.|…|^(?:your|example|changeme|placeholder|test|xxx|\*+|•+)|^Data Source=", re.I)


def credentials(text: str, suffix: str) -> list[tuple[int, str]]:
    out = [(m.start(), f"hard-coded credential ({what})") for rx, what in _SECRET_SHAPES for m in re.finditer(rx, text)]
    if suffix in (".cs", ".json", ".ps1", ".sh"):
        for m in _ASSIGNED.finditer(text):
            v = m.group(2)
            # A credential mixes letters and digits; a config path, sentence or identifier doesn't.
            if not _PLACEHOLDER.search(v) and ":" not in v and re.search(r"\d", v) and re.search(r"[A-Za-z]", v):
                out.append((m.start(), f"hard-coded credential ({m.group(1)})"))
    return out


def scan_text(name: str, text: str) -> list[tuple[int, str]]:
    """(line, problem) for one file."""
    suffix = Path(name).suffix
    hits: list[tuple[int, str]] = []
    if suffix == ".cs":
        code = cs_scan.strip_comments(text)
        for rule in (access_token_in_query, unchecked_remove, known_proxies_cleared, no_sandbox):
            hits += [(line_of(code, at), msg) for at, msg in rule(code)]
    if suffix in (".tsx", ".ts", ".jsx", ".js"):
        hits += [(line_of(text, at), msg) for at, msg in unsafe_html(text)]
        hits += [(line_of(text, m.start()), "JWT put in a URL (?access_token=)")
                 for m in re.finditer(r"[?&]access_token=", text)]
    hits += [(line_of(text, m.start()), "gen-prompt.me") for m in re.finditer(r"gen-prompt\.me", text, re.I)]
    hits += [(line_of(text, at), msg) for at, msg in credentials(text, suffix)]
    return sorted(set(hits))


def scan_app(app_dir: Path) -> list[str]:
    out = []
    files: list[Path] = []
    for d, dirs, names in os.walk(app_dir):
        dirs[:] = [x for x in dirs if x not in SKIP_DIRS]
        files += [Path(d, n) for n in names]
    for p in sorted(files):
        if p.suffix not in TEXT or USER_FILES.match(p.name):
            continue
        rel = p.relative_to(app_dir)
        out += [f"{rel.as_posix()}:{line}: {msg}"
                for line, msg in scan_text(p.name, p.read_text(encoding="utf-8", errors="ignore"))]
    return out


def main(argv: list[str] | None = None) -> int:
    args = list(sys.argv[1:] if argv is None else argv)
    root = REPO
    if "--root" in args:
        i = args.index("--root")
        root = Path(args[i + 1]).resolve()
        del args[i:i + 2]
    slugs = args or [a["slug"] for a in json.loads((HERE / "manifest.json").read_text(encoding="utf-8"))["apps"]]
    bad = 0
    for slug in slugs:
        if not (root / slug).is_dir():
            print(f"{slug:28} MISSING under {root}")
            bad += 1
            continue
        hits = scan_app(root / slug)
        bad += bool(hits)
        print(f"{slug:28} {'ok' if not hits else f'{len(hits)} problem(s)'}")
        for h in hits:
            print(f"    {h}")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
