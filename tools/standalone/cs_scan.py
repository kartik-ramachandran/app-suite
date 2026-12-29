"""C# source scanning helpers for the standalone-app generator.

Pure functions only (no file system), so tests/ can exercise them directly.
This is a lexer-level approximation, not Roslyn: it knows enough about C#
strings, comments and namespaces to decide which parent types a file refers
to, and errs on the side of including a type when unsure.
"""
from __future__ import annotations

import re

# ───────────────────────────── strip_code ──────────────────────────────


def _string_start(s: str, i: int) -> tuple[int, int, bool, int] | None:
    """If a string literal starts at i, return (dollars, quotes, verbatim, body_start)."""
    j, dollars, verbatim = i, 0, False
    while j < len(s) and s[j] in "$@":
        if s[j] == "$":
            dollars += 1
        else:
            if verbatim:
                return None
            verbatim = True
        j += 1
    if j >= len(s) or s[j] != '"':
        return None
    if j > i and i > 0 and (s[i - 1].isalnum() or s[i - 1] == "_"):
        return None
    if verbatim:  # verbatim strings are never raw; "" inside them is an escaped quote
        return dollars, 1, True, j + 1
    q = 0
    while j + q < len(s) and s[j + q] == '"':
        q += 1
    if q >= 3:
        return dollars, q, False, j + q
    # q == 2 is the empty string "": the body starts at the quote that closes it.
    return dollars, 1, False, j + 1


def _scan_hole(s: str, i: int, close: str) -> tuple[str, int]:
    """Scan an interpolation hole starting at i (just after its opening brace(s)).
    Returns (stripped expression text, index just after the closing brace(s))."""
    out: list[str] = []
    depth = 0
    while i < len(s):
        if depth == 0 and s.startswith(close, i):
            return "".join(out), i + len(close)
        c = s[i]
        if c == "{":
            depth += 1
        elif c == "}":
            depth -= 1
        if c in '$@"' and _string_start(s, i):
            text, i = _scan_string(s, i)
            out.append(text)
            continue
        if c == "'":
            text, i = _scan_char(s, i)
            out.append(text)
            continue
        out.append(c)
        i += 1
    return "".join(out), i


def _scan_char(s: str, i: int) -> tuple[str, int]:
    j = i + 1
    while j < len(s) and s[j] != "'" and s[j] != "\n":
        j += 2 if s[j] == "\\" else 1
    return "' '", min(j + 1, len(s))


def _scan_string(s: str, i: int) -> tuple[str, int]:
    """Scan a string literal at i. Returns ('""' plus the code of any interpolation
    holes, index after the literal)."""
    dollars, quotes, verbatim, j = _string_start(s, i)  # type: ignore[misc]
    holes: list[str] = []
    if quotes >= 3:  # raw string literal: """ ... """ (possibly $$"""...""")
        end_q = '"' * quotes
        open_b, close_b = "{" * max(dollars, 1), "}" * max(dollars, 1)
        while j < len(s):
            if s.startswith(end_q, j):
                j += quotes
                while j < len(s) and s[j] == '"':
                    j += 1
                break
            if dollars and s.startswith(open_b, j) and not s.startswith(open_b + "{", j):
                h, j = _scan_hole(s, j + len(open_b), close_b)
                holes.append(h)
                continue
            j += 1
    else:
        while j < len(s):
            c = s[j]
            if verbatim:
                if c == '"':
                    if j + 1 < len(s) and s[j + 1] == '"':
                        j += 2
                        continue
                    j += 1
                    break
            else:
                if c == "\\":
                    j += 2
                    continue
                if c == '"' or c == "\n":
                    j += 1
                    break
            if dollars:
                if s.startswith("{{", j):
                    j += 2
                    continue
                if c == "{":
                    h, j = _scan_hole(s, j + 1, "}")
                    holes.append(h)
                    continue
            j += 1
    text = '""' + "".join(f" {strip_code(h)} " for h in holes)
    return text, j


def strip_code(s: str) -> str:
    """Remove comments and string/char contents so identifier scans see only code.

    Handles regular, verbatim (@""), interpolated ($"" / $@"" / @$""), and raw
    (\"\"\"...\"\"\", $\"\"\"...\"\"\", $$\"\"\"...\"\"\") string literals. The code inside
    interpolation holes is kept, since it can name types."""
    out: list[str] = []
    i, n = 0, len(s)
    while i < n:
        c = s[i]
        if c == "/" and i + 1 < n and s[i + 1] == "/":
            k = s.find("\n", i)
            i = n if k == -1 else k
            out.append(" ")
            continue
        if c == "/" and i + 1 < n and s[i + 1] == "*":
            k = s.find("*/", i + 2)
            i = n if k == -1 else k + 2
            out.append(" ")
            continue
        if c in '$@"' and _string_start(s, i):
            text, i = _scan_string(s, i)
            out.append(text)
            continue
        if c == "'" and not (i > 0 and (s[i - 1].isalnum() or s[i - 1] == "_")):
            text, i = _scan_char(s, i)
            out.append(text)
            continue
        out.append(c)
        i += 1
    return "".join(out)


def strip_comments(s: str) -> str:
    """Remove comments, keep strings (SQL and route templates live in them)."""
    blank = blank_code(s)
    out: list[str] = []
    i, n = 0, len(s)
    while i < n:
        c = s[i]
        if c == "/" and blank[i] == " " and s[i + 1:i + 2] in ("/", "*"):
            k = s.find("\n", i) if s[i + 1] == "/" else s.find("*/", i + 2)
            i = n if k == -1 else k + (0 if s[i + 1] == "/" else 2)
            out.append(" ")
            continue
        if c in '$@"' and _string_start(s, i):
            _, j = _scan_string(s, i)
            out.append(s[i:j])
            i = j
            continue
        if c == "'" and not (i > 0 and (s[i - 1].isalnum() or s[i - 1] == "_")):
            _, j = _scan_char(s, i)
            out.append(s[i:j])
            i = j
            continue
        out.append(c)
        i += 1
    return "".join(out)


def blank_code(s: str) -> str:
    """Like strip_code, but length-preserving: comments and string/char literals
    become spaces (newlines kept), so indexes into the result index the source.
    Use it for brace matching."""
    out = list(s)
    i, n = 0, len(s)

    def blank(a: int, b: int) -> None:
        for k in range(a, min(b, n)):
            if out[k] != "\n":
                out[k] = " "

    while i < n:
        c = s[i]
        if c == "/" and i + 1 < n and s[i + 1] == "/":
            k = s.find("\n", i)
            k = n if k == -1 else k
            blank(i, k)
            i = k
            continue
        if c == "/" and i + 1 < n and s[i + 1] == "*":
            k = s.find("*/", i + 2)
            k = n if k == -1 else k + 2
            blank(i, k)
            i = k
            continue
        if c in '$@"' and _string_start(s, i):
            _, j = _scan_string(s, i)
            blank(i, j)
            i = j
            continue
        if c == "'" and not (i > 0 and (s[i - 1].isalnum() or s[i - 1] == "_")):
            _, j = _scan_char(s, i)
            blank(i, j)
            i = j
            continue
        i += 1
    return "".join(out)


# ──────────────────────────── identifiers ──────────────────────────────

def pascal_idents(code: str) -> set[str]:
    """Every PascalCase identifier (the old, permissive scan)."""
    return set(re.findall(r"\b[A-Z][A-Za-z0-9_]*\b", code))


_KEYWORDS_BEFORE_NAME = {"return", "await", "throw", "yield", "case", "in", "is", "as", "new", "typeof",
                         "nameof", "using", "static", "out", "ref", "params", "this", "base", "else",
                         "goto", "when", "where", "select", "from", "orderby", "by", "into", "on",
                         "equals", "group", "let", "join", "not", "and", "or", "with"}


def type_refs(code: str, namespace_parts: set[str] | frozenset[str] = frozenset()) -> set[str]:
    """PascalCase identifiers in stripped code that can be TYPE references.

    Dropped (they are members, not types):
      • `.Name` member access — unless every segment before it is a namespace
        part (`Services.Foo`, `PromptDashboard.Api.Models.User`);
      • `Name(` method calls — unless preceded by `new`, `[` or `,`/`(` inside an
        attribute-ish position (kept conservatively);
      • declared member names: `<type> Name {` / `=>` / `;` / `=`, and
        object-initializer names `{ Name =` / `, Name =`.
    When in doubt, the identifier is kept."""
    refs: set[str] = set()
    for m in re.finditer(r"\b[A-Z][A-Za-z0-9_]*\b", code):
        name, a, b = m.group(0), m.start(), m.end()
        if name in refs:
            continue
        head = code[max(0, a - 300):a]       # bounded look-behind window (keeps this linear)
        before = head.rstrip()
        after = code[b:b + 40].lstrip()
        # Member access.
        if before.endswith(".") or before.endswith("?."):
            chain = re.search(r"((?:[A-Za-z_]\w*\s*\.\s*)+)$", head)
            if not chain:
                continue
            segs = [x.strip() for x in chain.group(1).split(".") if x.strip()]
            if not segs or not all(x in namespace_parts or x == "global::" for x in segs):
                continue
        # Method call (not a constructor or attribute).
        if after.startswith("(") or re.match(r"<[^<>;(){}]*>\s*\(", after):
            prev = re.search(r"(\bnew|\[|,|\()\s*$", head)
            if not prev:
                continue
        # Object / anonymous initializer member name: `{ Name =` or `, Name =`.
        if re.match(r"=(?![=>])", after) and re.search(r"[{,]\s*$", head):
            continue
        # Declared member name: `Type Name {`, `Type Name =>`, `Type Name;`, `Type Name =`.
        if re.match(r"(\{|=>|;|=(?!=))", after):
            pm = re.search(r"([A-Za-z_][\w<>,?\[\]. ]*?)\s+$", head)
            prev_tok = re.search(r"([A-Za-z_]\w*)[\s?\]>]*$", head)
            if pm and prev_tok and prev_tok.group(1) not in _KEYWORDS_BEFORE_NAME:
                continue
        refs.add(name)
    return refs


# ──────────────────────────── namespaces ───────────────────────────────

def file_namespace(code: str) -> str:
    m = re.search(r"^\s*namespace\s+([\w.]+)", code, re.M)
    return m.group(1) if m else ""


def file_usings(code: str) -> set[str]:
    """Namespaces imported by `using X;` / `global using X;` (aliases and statics excluded)."""
    return set(re.findall(r"^\s*(?:global\s+)?using\s+(?!static\b)([\w.]+)\s*;", code, re.M))


def visible_namespaces(code: str) -> set[str]:
    """Namespaces whose types a file can name unqualified: its own namespace,
    every enclosing namespace, and its usings."""
    ns = file_namespace(code)
    out = set(file_usings(code))
    parts = ns.split(".") if ns else []
    for k in range(1, len(parts) + 1):
        out.add(".".join(parts[:k]))
    out.add("")  # the global namespace
    return out


def resolve_type(name: str, candidates: dict[str, str], ref_code: str) -> tuple[list[str], bool]:
    """Pick the defining file(s) for `name` as seen from a file whose stripped
    code is `ref_code`. `candidates` maps defining file -> its namespace.

    Returns (files, ambiguous). A single candidate is always returned. With
    several, the ones whose namespace is visible (own namespace chain or a
    using) win; a fully-qualified mention (`Ns.Name`) also selects. Partial
    types (several files, same namespace) all come back together. If nothing
    is visible, every candidate is returned and ambiguous=True."""
    files = sorted(candidates)
    if len(files) <= 1:
        return files, False
    vis = visible_namespaces(ref_code)
    picked = [f for f in files if candidates[f] in vis]
    qualified = [f for f in files if candidates[f]
                 and re.search(rf"\b{re.escape(candidates[f])}\s*\.\s*{re.escape(name)}\b", ref_code)]
    sel = sorted(set(picked) | set(qualified))
    if sel:
        return sel, False
    return files, True
