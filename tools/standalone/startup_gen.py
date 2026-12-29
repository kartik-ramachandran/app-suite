"""Derive an app's startup code and raw-SQL schema from the parent's.

The parent wires itself up in Startup/*.cs (extension methods on
IServiceCollection), an HTTP pipeline in Program.cs, and one ordered list of
schema steps in Data/SchemaStatements.cs. An app gets the same source, minus
the statements that name types or tables it doesn't have — so a security fix in
the parent's startup reaches every app without being retyped here.

Pure functions over source text; extract.py does the file work. The parser is
a statement splitter on top of cs_scan.blank_code, not Roslyn: it handles
expression statements, `if` blocks, local functions and `return`, which is all
the parent's startup uses. Anything it can't place raises StartupError.
"""
from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Callable

import cs_scan


class StartupError(RuntimeError):
    pass


# ───────────────────────────── statements ──────────────────────────────

@dataclass
class Stmt:
    lead: str                    # whitespace and comments in front
    text: str                    # the statement itself (for `if`: everything, block included)
    header: str = ""             # `if (...)` for a block statement
    body: list["Stmt"] = field(default_factory=list)
    braces: bool = False         # the body was a { } block
    tail: str = ""               # whitespace/comments before the closing brace

    @property
    def is_block(self) -> bool:
        return bool(self.header)


def _match(blank: str, i: int, open_c: str, close_c: str) -> int:
    """Index of the bracket closing the one at i."""
    depth = 0
    for k in range(i, len(blank)):
        if blank[k] == open_c:
            depth += 1
        elif blank[k] == close_c:
            depth -= 1
            if depth == 0:
                return k
    raise StartupError(f"unbalanced {open_c}{close_c}")


_LOCAL_FN = re.compile(r"(?:static\s+|async\s+)*[\w<>?\[\],. ]+\s+\w+(?:<[^>]*>)?\s*\([^)]*\)\s*$", re.S)


def _one(src: str, blank: str, j: int, end: int, lead: str) -> tuple[Stmt, int]:
    """Parse the statement starting at j (a non-space, non-comment position)."""
    m = re.compile(r"(if|foreach|while|for|using)\s*\(").match(blank, j)
    if m:
        close = _match(blank, m.end() - 1, "(", ")")
        header = src[j:close + 1]
        k = close + 1
        while k < end and blank[k].isspace():
            k += 1
        if blank[k] == "{":
            stop = _match(blank, k, "{", "}")
            body, tail = split(src, blank, k + 1, stop)
            nxt = stop + 1
            braces = True
        else:
            child, nxt = _one(src, blank, k, end, src[close + 1:k])
            body, tail, braces = [child], "", False
        # An else keeps the whole chain together: it is never filtered in part.
        e = re.compile(r"\s*else\b").match(blank, nxt)
        if e:
            k = e.end()
            while blank[k].isspace():
                k += 1
            if blank[k] == "{":
                nxt = _match(blank, k, "{", "}") + 1
            else:
                _, nxt = _one(src, blank, k, end, "")
            return Stmt(lead, src[j:nxt]), nxt
        return Stmt(lead, src[j:nxt], header, body, braces, tail), nxt

    depth = 0
    for k in range(j, end):
        c = blank[k]
        if c in "([{":
            if c == "{" and depth == 0 and _LOCAL_FN.match(blank[j:k]):
                stop = _match(blank, k, "{", "}")
                return Stmt(lead, src[j:stop + 1]), stop + 1
            depth += 1
        elif c in ")]}":
            depth -= 1
        elif c == ";" and depth == 0:
            return Stmt(lead, src[j:k + 1]), k + 1
    raise StartupError(f"statement without an end: {src[j:j + 80]!r}")


def split(src: str, blank: str | None = None, start: int = 0, end: int | None = None) -> tuple[list[Stmt], str]:
    """Statements in src[start:end] and the trailing whitespace/comments."""
    blank = blank if blank is not None else cs_scan.blank_code(src)
    end = len(src) if end is None else end
    out: list[Stmt] = []
    i = start
    while True:
        j = i
        while j < end and blank[j].isspace():
            j += 1
        if j >= end:
            return out, src[i:end]
        st, i = _one(src, blank, j, end, src[i:j])
        out.append(st)


def flatten(stmts: list[Stmt], conds: tuple[str, ...] = ()) -> list[tuple[Stmt, tuple[str, ...]]]:
    """Leaf statements with the `if (...)` headers around them."""
    out: list[tuple[Stmt, tuple[str, ...]]] = []
    for s in stmts:
        if s.is_block:
            out += flatten(s.body, conds + (s.header,))
        else:
            out.append((s, conds))
    return out


def render(stmts: list[Stmt], keep: Callable[[str], bool]) -> str:
    """The statements `keep` accepts, with their own comments; a block left
    empty goes too."""
    out: list[str] = []
    for s in stmts:
        if not s.is_block:
            if keep(s.text):
                out.append(s.lead + s.text)
            continue
        inner = render(s.body, keep)
        if not inner:
            continue
        gap = s.text[len(s.header):]
        ws = gap[:len(gap) - len(gap.lstrip())]
        out.append(s.lead + s.header + (f"{ws}{{{inner}{s.tail}}}" if s.braces else inner))
    return "".join(out)


# ──────────────────────── service registrations ────────────────────────

@dataclass
class ExtMethod:
    name: str
    start: int       # just after the opening brace
    end: int         # the closing brace


_EXT_RE = re.compile(r"public\s+static\s+IServiceCollection\s+(\w+)\s*\(\s*this\s+IServiceCollection\s+(\w+)[^{;]*\{")


def ext_methods(src: str) -> list[ExtMethod]:
    blank = cs_scan.blank_code(src)
    return [ExtMethod(m.group(1), m.end(), _match(blank, m.end() - 1, "{", "}")) for m in _EXT_RE.finditer(blank)]


def filter_startup_file(src: str, keep: Callable[[str], bool]) -> tuple[str, set[str]]:
    """Drop the statements `keep` refuses from each IServiceCollection extension
    method. Returns (source, names of the methods that still register something);
    a method that registers nothing is removed from the source."""
    live: set[str] = set()
    blank = cs_scan.blank_code(src)
    for m in reversed(ext_methods(src)):
        stmts, tail = split(src, blank, m.start, m.end)
        body = render(stmts, keep)
        # Locals nothing reads any more.
        while True:
            again, t2 = split(body)
            dead = set()
            for s in again:
                v = re.match(r"var\s+(\w+)\s*=", s.text)
                if v and len(re.findall(rf"\b{v.group(1)}\b", cs_scan.strip_code(body))) == 1:
                    dead.add(s.text)
            if not dead:
                break
            body = render(again, lambda t: t not in dead)
        code = cs_scan.strip_code(body)
        if re.search(r"\bservices\.(?:Add|Configure|TryAdd|Replace)\w*\b|\(services\b", code):
            live.add(m.name)
            src = src[:m.start] + body + tail + src[m.end:]
        else:
            # Whole method, with its doc comment and attributes.
            sig = blank.rfind("public", 0, m.start)
            above = src[:sig]
            above = re.sub(r"(?:[ \t]*///[^\n]*\n)+[ \t]*$", "", above)
            src = above.rstrip(" \t") + src[m.end + 1:].lstrip("\r\n")
        blank = cs_scan.blank_code(src)
    return src, live


def registration_filter(defs: dict[str, set[str]], held: set[str], refs: Callable[[str], set[str]],
                        missing: set[str]) -> Callable[[str], bool]:
    """keep() for the parent's registrations: a statement stays when every
    parent type it names is in the app, goes when none is, and when only some
    are, the rest are added to `missing` so the caller can pull them in."""
    def keep(text: str) -> bool:
        types = {t for t in refs(cs_scan.strip_code(text)) if t in defs}
        if types <= held:
            return True
        if types & held:
            missing.update(types - held)
        return False
    return keep


def program_calls(program: str) -> tuple[list[tuple[str, str]], str, str]:
    """(the `.AddX(args)` calls chained or made on builder.Services, the source
    before Build, the source after it)."""
    m = re.search(r"^var app = builder\.Build\(\);", program, re.M)
    if not m:
        raise StartupError("parent Program.cs: 'var app = builder.Build();' not found")
    before, after = program[:m.start()], program[m.end():]
    first = re.search(r"^var builder\b", before, re.M)
    if not first:
        raise StartupError("parent Program.cs: 'var builder = ...' not found")
    calls: list[tuple[str, str]] = []
    stmts, _ = split(before[first.start():])
    for s, _conds in flatten(stmts):
        blank = cs_scan.blank_code(s.text)
        head = re.match(r"builder\s*\.\s*Services", blank)
        if not head:
            continue
        k = head.end()
        while True:
            c = re.compile(r"\s*\.\s*(\w+)\s*(?:<[^()]*>)?\s*\(").match(blank, k)
            if not c:
                break
            close = _match(blank, c.end() - 1, "(", ")")
            calls.append((c.group(1), s.text[c.end():close].strip()))
            k = close + 1
    return calls, before, after


def pipeline(after: str) -> list[Stmt]:
    """Statements after Build, up to app.Run()."""
    m = re.search(r"^app\.Run\(", after, re.M)
    if not m:
        raise StartupError("parent Program.cs: 'app.Run(' not found")
    return split(after[:m.start()])[0]


def method_body(src: str, name: str) -> tuple[list[Stmt], str] | None:
    """(statements, parameter list) of a method, or None."""
    blank = cs_scan.blank_code(src)
    m = re.search(rf"\b(?:Task|void)(?:<[^>]*>)?\s+{re.escape(name)}\s*\(([^)]*)\)\s*\{{", blank)
    if not m:
        return None
    return split(src, blank, m.end(), _match(blank, m.end() - 1, "{", "}"))[0], src[m.start(1):m.end(1)]


# ─────────────────────────────── schema ────────────────────────────────

_ARRAY_RE = re.compile(r"private\s+static\s+readonly\s+(?:SchemaStep|\([^)]*\))\s*\[\]\s+(\w+)\s*=\s*\{")
_SQL_TABLE = r'(?:""|\\"|")?(\w+)'


def _elements(src: str, blank: str, start: int, end: int) -> list[tuple[str, str]]:
    """Top-level comma-separated elements of an initializer: (lead, text)."""
    out, depth, i = [], 0, start
    def push(a: int, b: int) -> None:
        j = a
        while j < b and blank[j].isspace():
            j += 1
        if j < b:
            out.append((src[a:j], src[j:b]))
    for k in range(start, end):
        c = blank[k]
        if c in "([{":
            depth += 1
        elif c in ")]}":
            depth -= 1
        elif c == "," and depth == 0:
            push(i, k)
            i = k + 1
    push(i, end)
    return out


@dataclass
class SchemaElement:
    kind: str               # table | index | column | heal
    table: str
    name: str


def classify_step(text: str) -> SchemaElement:
    t = text.strip()
    m = re.match(r'Table\(\s*"(\w+)"', t)
    if m:
        return SchemaElement("table", m.group(1), m.group(1))
    m = re.match(r'Index\(\s*"(\w+)"', t)
    if m:
        on = re.search(rf'\bON\s+{_SQL_TABLE}(?:""|\\"|")?\s*\(', t)
        if on:
            return SchemaElement("index", on.group(1), m.group(1))
    m = re.match(r'(?:new\s+AddColumnStep)?\(\s*"(\w+)"\s*,\s*"(\w+)"', t)
    if m:
        return SchemaElement("column", m.group(1), m.group(2))
    m = re.match(r'new\s+(?:ConditionalStep|SqlStep)\(\s*"([^"]*)"', t)
    if m:
        return SchemaElement("heal", "", m.group(1))
    raise StartupError(f"parent SchemaStatements: step not recognised: {t[:100]!r}")


def filter_schema(src: str, used: Callable[[str], bool], ef_tables: set[str], postgres: bool
                  ) -> tuple[str, list[str], list[str]]:
    """The parent's SchemaStatements holding only the steps an app needs.

    A table is needed when the app's code names it (`used`). For a table EF
    maps in this app only the indexes stay: EnsureCreated / SchemaReconciler own
    its columns. "Heal" steps (they DROP tables mistyped by early parent builds)
    never apply to an app and are left out, so nothing here can lose data.
    Returns (source, raw tables created, heal steps left out)."""
    blank = cs_scan.blank_code(src)
    arrays = list(_ARRAY_RE.finditer(blank))
    names = [m.group(1) for m in arrays]
    if "Shared" not in names or "SqliteOnly" not in names:
        raise StartupError(f"parent SchemaStatements changed shape: arrays found {names}")
    tables: list[str] = []
    healed: list[str] = []
    for m in reversed(arrays):
        end = _match(blank, m.end() - 1, "{", "}")
        kept: list[str] = []
        for lead, text in _elements(src, blank, m.end(), end):
            e = classify_step(text)
            if e.kind == "heal":
                healed.append(e.name)
                continue
            if (m.group(1) == "PostgresOnly" and not postgres) or not used(e.table):
                continue
            if e.table in ef_tables and e.kind != "index":
                continue
            if e.kind == "table" and e.table not in tables:
                tables.append(e.table)
            lead = lead if lead.strip() else "\n        "
            kept.append(re.sub(r"\n\s*\n+(?=\s)", "\n", lead) + text)
        src = src[:m.end()] + ",".join(kept) + (",\n    " if kept else "\n    ") + src[end:]
    return src, sorted(tables), sorted(set(healed))


def names_table(code_no_comments: str, table: str) -> bool:
    """Does the code use this table? Raw SQL names it after a SQL keyword or in
    (escaped) quotes; the bare word in prose or an identifier doesn't count."""
    t = re.escape(table)
    return re.search(rf'(?:\b(?:FROM|INTO|UPDATE|JOIN|TABLE|EXISTS)\s+(?:""|\\"|")?|["\'\[`]){t}(?![A-Za-z0-9_])',
                     code_no_comments) is not None
