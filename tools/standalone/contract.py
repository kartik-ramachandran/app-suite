"""Frontend -> backend route contract check for the standalone apps.

Backend: every controller action's full route template (class [Route] +
action [HttpX("...")] / [Route("...")], absolute "/api/..." and "~/" honoured,
[controller]/[action] tokens filled in).
Frontend: every API path the code calls through `api.get/post/...(...)`,
`axios.x(...)`, `fetch(...)`, `apiFetch(...)` or `openAuthedEventSource(...)`, with `${...}` holes and `'/x/' + id`
concatenations turned into parameter segments.

A call matches a template when both have the same segments, where a template
parameter ({id}, {id:int}, {id?}, {*rest}) matches anything and a frontend
hole matches any segment. Verbs are not compared. Pure functions only.
"""
from __future__ import annotations

import re

HOLE = "{}"          # a frontend segment whose value is only known at run time
TAIL = "{...}"       # the frontend path continues with a run-time value


# ─────────────────────────────── backend ───────────────────────────────

def _attr_templates(s: str) -> list[str]:
    out = []
    for m in re.finditer(r'\[(?:Http(?:Get|Post|Put|Delete|Patch|Head|Options)|Route)\s*(?:\(\s*"([^"]*)"[^\]]*\))?\s*\]', s):
        out.append(m.group(1) or "")
    return out


def _block_end(src: str, open_at: int) -> int:
    """Index just past the brace block opening at src[open_at] == '{', skipping
    string and char literals (route templates contain braces)."""
    depth, k = 0, open_at
    while k < len(src):
        c = src[k]
        if c == '"':
            verbatim = k > 0 and src[k - 1] == "@"
            k += 1
            while k < len(src):
                if verbatim and src[k] == '"' and src[k + 1:k + 2] == '"':
                    k += 2
                    continue
                if not verbatim and src[k] == "\\":
                    k += 2
                    continue
                if src[k] == '"':
                    break
                k += 1
        elif c == "'":
            k += 3 if src[k + 1:k + 2] != "\\" else 4
            continue
        elif c == "{":
            depth += 1
        elif c == "}":
            depth -= 1
            if depth == 0:
                return k + 1
        k += 1
    return len(src)


def controller_templates(src: str, controller_name: str) -> list[str]:
    """Full route templates ('api/plants/{id}/diagnose') of one controller file
    (comments already removed). Each controller class is read to the end of its
    own brace block, so nested types don't cut its actions off."""
    out: list[str] = []
    for cm in re.finditer(r"\bclass\s+(\w+)[^{;]*?:\s*[^{;]*\b\w*Controller(?:Base)?\b[^{;]*\{", src):
        cls = cm.group(1)
        # Class attributes: the [ ... ] runs just above `class` (after the previous `}`/`;`).
        head_start = max(src.rfind("}", 0, cm.start()), src.rfind(";", 0, cm.start()), 0)
        head = src[head_start:cm.start()]
        prefixes = [m.group(1) for m in re.finditer(r'\[Route\s*\(\s*"([^"]*)"', head)] or [""]
        body = src[cm.end():_block_end(src, cm.end() - 1)]
        name = cls[:-len("Controller")] if cls.endswith("Controller") else controller_name
        actions = _attr_templates(body) or [""]
        for action in actions:
            for prefix in prefixes:
                if action.startswith("/") or action.startswith("~/"):
                    t = action.lstrip("~").lstrip("/")
                else:
                    t = "/".join(x for x in (prefix.strip("/"), action.strip("/")) if x)
                t = t.replace("[controller]", name.lower())
                out.append(t)
    return sorted(set(out))


def split_template(t: str) -> list[str]:
    return [s for s in t.strip("/").split("/") if s]


# ─────────────────────────────── frontend ──────────────────────────────

_CALL = re.compile(
    r"""(?:\b(?:api|axios|apiClient|client|http)\s*\.\s*(?:get|post|put|patch|delete)\s*(?:<[^>()]*>)?\s*\(\s*"""
    r"""|\b(?:fetch|apiFetch|openAuthedEventSource)\s*\(\s*)""")


def _read_literal(s: str, i: int) -> tuple[str, int] | None:
    """Read a JS string/template literal at s[i]; holes become \x00."""
    if i >= len(s) or s[i] not in "'\"`":
        return None
    q, j, out = s[i], i + 1, []
    while j < len(s) and s[j] != q:
        if s[j] == "\\":
            out.append(s[j + 1:j + 2])
            j += 2
            continue
        if q == "`" and s.startswith("${", j):
            depth, k = 1, j + 2
            while k < len(s) and depth:
                depth += {"{": 1, "}": -1}.get(s[k], 0)
                k += 1
            out.append("\x00")
            j = k
            continue
        out.append(s[j])
        j += 1
    return "".join(out), j + 1


def normalise_call(lit: str, concatenated: bool) -> list[str] | None:
    """Turn a called URL literal into path segments under /api (None = not an API path)."""
    if "?" in lit or "#" in lit:
        lit = re.split(r"[?#]", lit, maxsplit=1)[0]
        concatenated = False          # whatever is appended goes into the query string
    # A leading hole is the API base (`${API_BASE}/x`, `${baseUrl}/x`).
    if lit.startswith("\x00"):
        lit = lit.lstrip("\x00")
    if not lit.startswith("/") or lit.startswith("//"):
        return None
    segs = lit.split("/")[1:]
    if segs and segs[0] == "api":
        segs = segs[1:]
    out: list[str] = []
    for k, seg in enumerate(segs):
        last = k == len(segs) - 1
        if seg == "":
            continue
        if "\x00" in seg:
            # `${id}` alone is one segment; `ab${x}` at the end may run on: prefix match.
            out.append(TAIL if last and seg != "\x00" and seg.endswith("\x00") else HOLE)
            continue
        out.append(seg.lower())
    if concatenated:
        if lit.endswith("/"):
            out.append(TAIL)               # '/x/' + id (+ '/more' ...)
        elif out:
            out[-1] = TAIL                 # '/x/ab' + rest: the last segment continues
    if not out or out[0] in (HOLE, TAIL):
        return None
    return out


def frontend_calls(src: str) -> list[list[str]]:
    calls = []
    for m in _CALL.finditer(src):
        r = _read_literal(src, m.end())
        if not r:
            continue
        lit, end = r
        concatenated = re.match(r"\s*\+", src[end:end + 5]) is not None
        segs = normalise_call(lit, concatenated)
        if segs:
            calls.append(segs)
    return calls


# ─────────────────────────────── matching ──────────────────────────────

def _seg_match(f: str, b: str) -> bool:
    if b.startswith("{"):
        return True
    if f == HOLE:
        return True
    return f == b.lower()


def matches(call: list[str], template: list[str]) -> bool:
    i = 0
    for i, b in enumerate(template):
        if b.startswith("{*") or b.startswith("{**"):
            return True
        if i >= len(call):
            # Template is longer: fine only if the rest is optional.
            return all(x.endswith("?}") for x in template[i:])
        f = call[i]
        if f == TAIL:
            return True
        if not _seg_match(f, b):
            return False
    rest = call[len(template):]
    return not rest or rest == [TAIL]


def unserved(calls: list[list[str]], templates: list[str]) -> list[str]:
    tpl = [split_template(t) for t in templates]
    tpl = [t[1:] if t and t[0] == "api" else t for t in tpl]
    out = set()
    for c in calls:
        if not any(matches(c, t) for t in tpl):
            out.add("/" + "/".join(c))
    return sorted(out)
