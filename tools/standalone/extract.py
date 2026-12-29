#!/usr/bin/env python3
"""
Extract GenPrompt modules into standalone full-stack apps.

Usage:  python tools/standalone/extract.py <app-slug> [<app-slug> ...] [--out DIR]
        python tools/standalone/extract.py --all [--out DIR]
        python tools/standalone/extract.py --list

  --out DIR   write the apps under DIR instead of the repo root (DIR/<slug>).
              Use it to try the generator without touching the real apps.

Exit code: 0 when every app generated cleanly; 1 when any app had an error
(its folder is then left exactly as it was — see "Transactional" below); 2 for
a bad command line. Warnings never fail the run but are printed and saved in
last-run.json.

Code is copied from the parent, not rewritten. For each app (see manifest.json):

  Backend  — start from the app's controllers, follow every top-level type
             they reference (plus interface implementations, extension-method
             classes, hosted services that consume them, and the DbSets they
             touch) to a fixed point, and copy exactly those files.
  Frontend — start from the app's pages, follow every relative import to a
             fixed point, and copy exactly those files.

The only edits made to copied code are mechanical and listed here:
  1. namespace PromptDashboard.Api -> <App>.Api
  2. KnowledgeWeaverService (the cross-module knowledge graph) is removed from
     every app except the one that IS the knowledge graph: its field, ctor
     parameter, assignment and fire-and-forget call statements go. Its return
     value is discarded at every call site but one, which becomes `Guid? x = null`.
  3. Data/PromptDbContext.cs is regenerated holding only the DbSets and entity
     configuration this app uses.
  4. User.Prompts navigation is dropped when the app has no Prompt entity.
  5. CSS: dark-mode rules are dropped (light theme only).
  6. manifest startup.rewrites: literal replacements in named parent files
     (e.g. the persona seeder's owner lookup); a rewrite that no longer
     matches is reported.
  7. Stubs (the only ones): gamefield/AgentStage.tsx draws nothing (the office
     animation is off in the desktop apps), and gamefield/index.ts drops the
     3D GameField export in apps that never use it (so `three` isn't shipped).

Shared scaffold (auth, CSRF guard, sign-in page, app shell) comes from the
hand-built, compile-verified travel-manager app.

Transactional: each app is generated into a staging folder next to its target
and swapped in only when generation (including every post-processor) fully
succeeded. User state in the old folder is carried over: frontend/node_modules,
frontend/package-lock.json, .env files, appsettings.json and appsettings.*.json
(not the .example), SQLite databases, key files (*.pem, *.key) and data folders
(uploads/, App_Data/). A failed app is left untouched and the run moves
on to the next one.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time
import uuid
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from suite_theme import suite_colours, suite_theme_css  # noqa: E402
from app_data_paths import rewrite_backend  # noqa: E402
import cs_scan  # noqa: E402
import contract  # noqa: E402
import csproj_prune  # noqa: E402
import css_purge  # noqa: E402
import overlays  # noqa: E402
import startup_gen  # noqa: E402

REPO = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
PARENT_API = REPO / "backend" / "PromptDashboard.Api"
PARENT_FE = REPO / "frontend"
TEMPLATE = REPO / "travel-manager"
TEMPLATES = HERE / "templates"
MANIFEST = HERE / "manifest.json"


class GenError(RuntimeError):
    """A generation step failed: the app is not swapped in."""


class Report:
    """Per-app warnings (printed, saved, never fatal) and errors (fail the run)."""

    def __init__(self) -> None:
        self.warnings: list[str] = []
        self.errors: list[str] = []

    def warn(self, msg: str) -> None:
        if msg not in self.warnings:
            self.warnings.append(msg)

    def error(self, msg: str) -> None:
        if msg not in self.errors:
            self.errors.append(msg)

# Parent files that are replaced by a template or regenerated. Everything under
# Startup/ is too: gen_startup filters it to the app.
BE_REPLACED = {
    "Program.cs",
    "Data/PromptDbContext.cs",
    "Data/AppDbContext.cs",              # an unused leftover in the parent
    "Data/DatabaseInitializer.cs",       # EF migrations + Postgres repairs; apps use EnsureCreated + SchemaReconciler
    "Data/PostgresRepairs.cs",
    "Data/SchemaStatements.cs",          # filtered to the app's tables (gen_schema)
    "Services/AuthService.cs",           # templates/AuthService.cs
    "Controllers/AuthController.cs",     # templates/AuthController.cs
}
# Parent files every app needs: the auth templates and the generated startup use them.
BE_FORCED = [
    "Models/User.cs", "Models/AuthModels.cs", "Models/EmailLoginRequest.cs",
    "Middleware/SecurityMiddleware.cs", "Middleware/FrontendGuardMiddleware.cs",
    "Services/Security/OneTimeCodeStore.cs", "Services/Security/OutboundHttp.cs",
    "Services/Security/SignedMediaUrls.cs", "Services/Security/UserSessionValidator.cs",
    "Services/AppUrls.cs",
]

# Hosted-service ctor deps that say nothing about which app it belongs to.
GENERIC_DEPS = {
    "PromptDbContext", "ILogger", "IConfiguration", "IServiceScopeFactory", "IServiceProvider",
    "IWebHostEnvironment", "IHttpClientFactory", "IHostEnvironment", "IMemoryCache",
}

FE_REPLACED = {"components/AuthenticatedLayout.tsx"}
# Parent files the generated shell itself imports.
FE_FORCED = ["components/PhosphorIcon.tsx", "components/layoutContext.ts"]
FE_BASE_DEPS = ["react", "react-dom", "react-router-dom", "axios", "@phosphor-icons/react", "@react-oauth/google"]


# ─────────────────────────────── helpers ────────────────────────────────

def read(p: Path) -> str:
    return p.read_text(encoding="utf-8", errors="ignore")


def write(p: Path, s: str) -> None:
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(s, encoding="utf-8")


strip_code = cs_scan.strip_code
pascal_idents = cs_scan.pascal_idents


# ─────────────────────────── backend index ─────────────────────────────

class BackendIndex:
    def __init__(self) -> None:
        self.src: dict[str, str] = {}
        for p in PARENT_API.rglob("*.cs"):
            rel = p.relative_to(PARENT_API).as_posix()
            if rel.startswith(("bin/", "obj/", "Migrations/")):
                continue
            self.src[rel] = read(p)

        self.defs: dict[str, set[str]] = {}          # top-level type -> files
        self.ext_methods: dict[str, set[str]] = {}   # extension method name -> files
        self.implements: dict[str, set[str]] = {}    # interface -> implementing files
        self.code: dict[str, str] = {rel: strip_code(s) for rel, s in self.src.items()}
        self.ns_of: dict[str, str] = {rel: cs_scan.file_namespace(c) for rel, c in self.code.items()}
        self.ns_parts: set[str] = {p for ns in self.ns_of.values() for p in ns.split(".") if p}
        for rel, s in self.src.items():
            if rel in BE_REPLACED or rel.startswith("Startup/"):
                continue
            code = self.code[rel]
            block_ns = re.search(r"^\s*namespace\s+[\w.]+\s*\{", code, re.M) is not None
            indent = r"(?: {4}|\t)?" if block_ns else ""
            for m in re.finditer(
                rf"^{indent}(?:\[[^\]]*\]\s*)*(?:(?:public|internal|static|sealed|abstract|partial|readonly|file|record)\s+)*"
                rf"(?:class|interface|record|enum|struct)\s+([A-Z]\w*)([^{{;]*)",
                code, re.M,
            ):
                name, tail = m.group(1), m.group(2)
                self.defs.setdefault(name, set()).add(rel)
                if ":" in tail:
                    for base in re.findall(r"\b([A-Z]\w*)\b", tail.split(":", 1)[1]):
                        self.implements.setdefault(base, set()).add(rel)
            for m in re.finditer(r"\bstatic\s+[\w<>\[\],.? ]+\s+([A-Z]\w*)\s*(?:<[^>]*>)?\s*\(\s*this\b", code):
                self.ext_methods.setdefault(m.group(1), set()).add(rel)

        self.dbsets: dict[str, str] = {}             # DbSet property -> entity type
        ctx = self.src["Data/PromptDbContext.cs"]
        for m in re.finditer(r"public\s+DbSet<(\w+)>\s+(\w+)", ctx):
            self.dbsets[m.group(2)] = m.group(1)

        # Startup/*.cs: the parent's DI registrations, in extension methods.
        self.startup: dict[str, str] = {rel: s for rel, s in self.src.items() if rel.startswith("Startup/")}
        if not self.startup:
            raise GenError("parent has no Startup/*.cs: this generator needs the parent's Startup extension methods")
        self.hosted: list[tuple[str, str]] = []      # (registration type, file)
        for rel in sorted(self.startup):
            for m in re.finditer(r"AddHostedService<([\w.]+)>", self.code[rel]):
                short = m.group(1).split(".")[-1]
                for f in self.defs.get(short, ()):
                    self.hosted.append((short, f))

    def files_for(self, t: str, ref_rel: str | None) -> tuple[list[str], bool]:
        """Defining files of type t as seen from ref_rel (namespace/using aware)."""
        cands = {f: self.ns_of.get(f, "") for f in self.defs.get(t, ())}
        if ref_rel is None or ref_rel not in self.code:
            return sorted(cands), len(cands) > 1
        return cs_scan.resolve_type(t, cands, self.code[ref_rel])

    def type_refs(self, code: str) -> set[str]:
        return cs_scan.type_refs(code, self.ns_parts)

    def ctor_deps(self, rel: str, cls: str) -> list[str]:
        m = re.search(rf"public\s+{cls}\s*\(([^)]*)\)", strip_code(self.src[rel]), re.S)
        if not m:
            return []
        deps = []
        for part in m.group(1).split(","):
            toks = part.strip().split()
            if len(toks) >= 2:
                deps.append(re.sub(r"<.*", "", toks[-2]))
        return deps


# ───────────────────────── backend transforms ──────────────────────────

def strip_weaver(s: str) -> str:
    """Remove KnowledgeWeaverService plumbing from a copied file."""
    if "KnowledgeWeaverService" not in s:
        return s
    field = re.search(r"KnowledgeWeaverService\s+(_\w+)\s*[;=]", s)
    param = re.search(r"KnowledgeWeaverService\s+([a-z]\w*)\s*[,)]", s)
    fname = field.group(1) if field else "_weaver"

    # Value-returning use: `var x = await _weaver.Capture(...);` -> `Guid? x = null;`
    s = re.sub(rf"var\s+(\w+)\s*=\s*await\s+{fname}\.\w+\((?:[^;]|;(?=[^\n]*\)))*?\);",
               r"Guid? \1 = null;", s)

    # Statement uses: `await _weaver.X(...);`, `_ = _weaver.X(...);`, `_weaver.X(...);`
    out, i = [], 0
    pat = re.compile(rf"(?:_\s*=\s*)?(?:await\s+)?{re.escape(fname)}\.\w+\(")
    while True:
        m = pat.search(s, i)
        if not m:
            out.append(s[i:])
            break
        # Only strip when this starts a statement.
        j = m.start() - 1
        while j >= 0 and s[j] in " \t\r\n":
            j -= 1
        if j >= 0 and s[j] not in ";{}":
            out.append(s[i:m.end()])
            i = m.end()
            continue
        # Find the matching close paren then the terminating ';'
        depth, k = 0, m.end() - 1
        in_str = None
        while k < len(s):
            c = s[k]
            if in_str:
                if c == "\\" and in_str == '"':
                    k += 2
                    continue
                if c == in_str:
                    in_str = None
            elif c in "\"'":
                in_str = c
            elif c == "(":
                depth += 1
            elif c == ")":
                depth -= 1
                if depth == 0:
                    break
            k += 1
        end = s.find(";", k)
        line_start = s.rfind("\n", 0, m.start()) + 1
        prefix = s[line_start:m.start()]
        if prefix.strip() == "":
            # Drop the whole line(s) including indentation and trailing newline.
            nl = s.find("\n", end)
            out.append(s[i:line_start])
            i = (nl + 1) if nl != -1 else end + 1
        else:
            out.append(s[i:m.start()])
            i = end + 1
    s = "".join(out)

    # Field, ctor parameter, assignment.
    s = re.sub(r"[ \t]*(?:private|protected|internal|public)?\s*(?:readonly\s+)?KnowledgeWeaverService\s+_\w+\s*;[ \t]*\r?\n", "", s)
    if param:
        p = param.group(1)
        s = re.sub(rf",\s*KnowledgeWeaverService\s+{p}\b", "", s)
        s = re.sub(rf"KnowledgeWeaverService\s+{p}\s*,\s*", "", s)
        s = re.sub(rf"KnowledgeWeaverService\s+{p}\b", "", s)
        s = re.sub(rf"[ \t]*(?:this\.)?{fname}\s*=\s*{p}\s*;[ \t]*\r?\n?", "", s)
        s = re.sub(rf"(?:this\.)?{fname}\s*=\s*{p}\s*;\s*", "", s)
    return s


def transform_cs(s: str, ns: str, keep_weaver: bool) -> str:
    s = s.replace("PromptDashboard.Api", ns)
    if not keep_weaver:
        s = strip_weaver(s)
    return s


def extract_entity_blocks(ctx: str) -> dict[str, list[str]]:
    """Return entity type -> list of `modelBuilder.Entity<T>(...);` blocks."""
    blocks: dict[str, list[str]] = {}
    for m in re.finditer(r"modelBuilder\.Entity<(\w+)>\(", ctx):
        depth, k = 0, m.end() - 1
        while k < len(ctx):
            if ctx[k] == "(":
                depth += 1
            elif ctx[k] == ")":
                depth -= 1
                if depth == 0:
                    break
            k += 1
        end = ctx.find(";", k) + 1
        line_start = ctx.rfind("\n", 0, m.start()) + 1
        blocks.setdefault(m.group(1), []).append(ctx[line_start:end])
    return blocks


# ─────────────────────────── backend closure ───────────────────────────

def backend_closure(ix: BackendIndex, app: dict, rep: Report | None = None,
                    extra_seeds: list[str] | tuple[str, ...] = ()) -> tuple[set[str], set[str], list[str]]:
    ns = app["namespace"]
    rep = rep or Report()
    keep_weaver = app.get("keepWeaver", False)
    seeds = [f"Controllers/{c}Controller.cs" if "/" not in c else c for c in app["controllers"]]
    seeds += BE_FORCED + app.get("extraBackend", []) + list(extra_seeds)
    files: set[str] = set()
    entities: set[str] = set()
    notes: list[str] = []
    lifted: dict[str, str] = {}   # type -> parent controller file it is lifted from
    ctx_blocks = extract_entity_blocks(ix.src["Data/PromptDbContext.cs"])
    has_prompt_entity = False
    # Entity types the DbContext maps -> the DbContext's own namespace view.
    ctx_rel = "Data/PromptDbContext.cs"

    # Self-contained modules (backend Modules/) belong to the parent app; an
    # app gets one only by naming it in "extraBackend".
    wanted_modules = {f.split("/")[1] for f in seeds if f.startswith("Modules/")}

    def module_ok(f: str) -> bool:
        return not f.startswith("Modules/") or f.split("/")[1] in wanted_modules

    def add_type(t: str, todo: list[str], ref_rel: str | None) -> None:
        cands, ambiguous = ix.files_for(t, ref_rel)
        if ambiguous:
            rep.warn(f"type {t} (used in {ref_rel}) is defined in {len(cands)} files and no namespace "
                     f"decides between them: copied all of {', '.join(cands)}")
        for f in cands:
            if f in BE_REPLACED or f in files or not module_ok(f):
                continue
            if f.endswith("Controller.cs") and "Controllers/" in f:
                # Never pull a whole controller in by a type reference; lift
                # just the type out of it instead (unless that controller is
                # already part of this app).
                if not (ix.defs.get(t, set()) & files):
                    lifted.setdefault(t, f)
                continue
            todo.append(f)

    todo = list(seeds)
    changed = True
    while changed:
        changed = False
        while todo:
            f = todo.pop()
            if f in files or f not in ix.src:
                if f not in ix.src:
                    rep.error(f"seed file not found in the parent backend: {f}")
                continue
            files.add(f)
            changed = True
            text = transform_cs(ix.src[f], ns, keep_weaver)
            if f == "Models/User.cs" and "Prompt" not in entities:
                text = re.sub(r".*ICollection<Prompt>.*\n", "", text)
            code = strip_code(text)
            idents = pascal_idents(code)          # every name, for member lookups
            # Names in type positions only (`Ns.Type` too, after the namespace change).
            for t in cs_scan.type_refs(code, ix.ns_parts | set(ns.split("."))):
                add_type(t, todo, f)
            for t in idents:
                for g in ix.ext_methods.get(t, ()):
                    if g not in files and g not in BE_REPLACED and module_ok(g):
                        todo.append(g)
            # DbSets touched by name -> entity types
            for prop, ent in ix.dbsets.items():
                if prop in idents and ent not in entities:
                    entities.add(ent)
                    add_type(ent, todo, ctx_rel)
                    for blk in ctx_blocks.get(ent, []):
                        for t in ix.type_refs(strip_code(blk)):
                            add_type(t, todo, ctx_rel)

        # Interface implementations of anything we hold.
        held = {t for t, fs in ix.defs.items() if fs & files}
        for iface in list(held):
            if not iface.startswith("I") or iface not in ix.implements:
                continue
            for impl in ix.implements[iface]:
                if impl not in files and impl not in BE_REPLACED and not impl.startswith("Controllers/") and module_ok(impl):
                    todo.append(impl)
        # Hosted services that consume something app-specific we hold.
        for cls, f in ix.hosted:
            if f in files or f in app.get("excludeHosted", []) or not module_ok(f):
                continue
            deps = [d for d in ix.ctor_deps(f, cls) if d not in GENERIC_DEPS]
            specific = [d for d in deps if ix.defs.get(d, set()) & files]
            if specific and all(ix.defs.get(d, set()) & files or d not in ix.defs for d in deps):
                todo.append(f)
                notes.append(f"hosted service {cls} included (consumes {', '.join(specific)})")
        if todo:
            changed = True

    # Entities referenced as types (navigation, explicit DbSet use) need DbSets too.
    for prop, ent in ix.dbsets.items():
        if any(f in files for f in ix.defs.get(ent, ())):
            entities.add(ent)
    has_prompt_entity = "Prompt" in entities
    if not has_prompt_entity:
        entities.discard("Prompt")
    # Lifted types whose defining controller ended up in the app anyway need no copy.
    lifted = {t: f for t, f in lifted.items() if not (ix.defs.get(t, set()) & files)}
    app["_lifted"] = dict(sorted(lifted.items()))
    return files, entities, notes


# ───────────────────────────── generators ──────────────────────────────

def gen_lifted_types(ix: BackendIndex, ns: str, types: dict[str, str]) -> str:
    """Copy individual top-level type declarations out of parent controller files.
    `types` maps each type to the controller file the closure resolved it to."""
    blocks, usings = [], {"using System.Text.Json.Serialization;"}
    for t, f in types.items():
        s = ix.src[f]
        for u in re.findall(r"^using [\w.]+;", s, re.M):
            usings.add(u)
        m = re.search(
            rf"^[ \t]*(?:\[[^\]]*\]\s*)*(?:(?:public|internal|sealed|static|partial|record)\s+)*"
            rf"(?:class|record|struct|enum|interface)\s+{t}\b", s, re.M)
        if not m:
            raise GenError(f"could not lift type {t} out of {f}")
        k = m.end()
        # Positional record ending in ';' or a brace-delimited body.
        semi, brace = s.find(";", k), s.find("{", k)
        if semi != -1 and (brace == -1 or semi < brace):
            end = semi + 1
        else:
            depth, j = 0, brace
            while j < len(s):
                if s[j] == "{":
                    depth += 1
                elif s[j] == "}":
                    depth -= 1
                    if depth == 0:
                        break
                j += 1
            end = j + 1
        blocks.append(f"// Lifted from parent {f}\n" + s[m.start():end].strip())
    body = "\n\n".join(blocks).replace("PromptDashboard.Api", ns)
    head = "\n".join(sorted(u.replace("PromptDashboard.Api", ns) for u in usings))
    return f"{head}\n\nnamespace {ns}.Controllers;\n\n{body}\n"


def gen_dbcontext(ix: BackendIndex, ns: str, entities: set[str]) -> str:
    ctx = ix.src["Data/PromptDbContext.cs"]
    sets = [f"    public DbSet<{ent}> {prop} {{ get; set; }}"
            for prop, ent in ix.dbsets.items() if ent in entities]
    blocks = extract_entity_blocks(ctx)
    cfg = []
    for ent, blks in blocks.items():
        if ent not in entities:
            continue
        for b in blks:
            if ent == "User" and "Prompt" not in entities:
                b = re.sub(r".*u\s*=>\s*u\.Prompts.*\n", "", b)
            cfg.append(b)
    return (
        "using Microsoft.EntityFrameworkCore;\n"
        f"using {ns}.Models;\n\n"
        f"namespace {ns}.Data;\n\n"
        "/// <summary>\n"
        "/// Generated from the parent app's PromptDbContext, holding only the entities\n"
        "/// this app uses. Built from empty with EnsureCreated (no migrations).\n"
        "/// </summary>\n"
        "public class PromptDbContext : DbContext\n{\n"
        "    public PromptDbContext(DbContextOptions<PromptDbContext> options) : base(options)\n    {\n    }\n\n"
        + "\n".join(sets) +
        "\n\n    protected override void OnModelCreating(ModelBuilder modelBuilder)\n    {\n"
        "        base.OnModelCreating(modelBuilder);\n\n"
        + "\n\n".join(cfg) +
        "\n    }\n}\n"
    ).replace("PromptDashboard.Api", ns)


def held_types(ix: BackendIndex, files: set[str]) -> set[str]:
    return {t for t, fs in ix.defs.items() if fs & files}


def gen_schema(ix: BackendIndex, ns: str, files: set[str], ef_tables: set[str],
               postgres: bool) -> tuple[dict[str, str], list[str]]:
    """Data/SchemaStatements.cs filtered to the raw tables this app's code names,
    and the runner that applies it. Returns ({file: text}, raw tables)."""
    corpus = "\n".join(cs_scan.strip_comments(ix.src[f]) for f in files)
    src, tables, _healed = startup_gen.filter_schema(
        ix.src["Data/SchemaStatements.cs"], lambda t: startup_gen.names_table(corpus, t), ef_tables, postgres)
    # Generated apps carry no self-contained modules, so no module tables.
    src = re.sub(r"\n[ \t]*// Tables owned by self-contained modules[^\n]*\n[ \t]*steps\.AddRange\([^\n]*FeatureModules\.Schema\(isSqlite\)\);", "", src)
    # Its history of where the parent's tables used to live says nothing about the app.
    src = re.sub(r"(?:^///[^\n]*\n)+(?=internal static class SchemaStatements)",
                 "/// <summary>\n/// The raw-SQL tables (no EF model) this app uses, filtered from the parent app's\n"
                 "/// SchemaStatements by tools/standalone/extract.py. Run once at startup by\n"
                 "/// <see cref=\"SchemaBootstrap\"/>; every step is idempotent and nothing is dropped.\n/// </summary>\n",
                 src, count=1, flags=re.M)
    runner = read(TEMPLATES / "SchemaBootstrap.cs").replace("__NS__", ns)
    runner = (re.sub(r"//#PG ", "", runner) if postgres
              else re.sub(r"(?m)^[ \t]*//#PG [^\n]*\n", "", runner))
    return {"Data/SchemaStatements.cs": src.replace("PromptDashboard.Api", ns),
            "Data/SchemaBootstrap.cs": runner}, tables


# builder.Services calls the generated Program.cs makes itself.
PROGRAM_OWN_CALLS = {"Configure", "AddControllers", "AddEndpointsApiExplorer", "AddSwaggerGen", "AddMemoryCache"}


def gen_startup(ix: BackendIndex, ns: str, app: dict, files: set[str], rep: Report) -> dict:
    """The parent's Startup/*.cs holding only this app's registrations.

    A registration is kept when every parent type it names is in the app, and
    dropped when none is; when only some are, the rest are returned in `missing`
    and the caller pulls them into the closure and calls again — so a
    registration is never half-dropped.

    Returns {"files": {path: text}, "calls": [".AddX(args)"], "missing": types,
             "hosted": [service names], "policies": {rate-limit policies}}."""
    calls, _before, _after = startup_gen.program_calls(ix.src["Program.cs"])
    missing: set[str] = set()
    keep = startup_gen.registration_filter(ix.defs, held_types(ix, files), ix.type_refs, missing)
    owner = {m.name: rel for rel, src in ix.startup.items() for m in startup_gen.ext_methods(src)}
    out: dict[str, str] = {}
    lines: list[str] = []
    live: dict[str, set[str]] = {}
    fe, be = f"http://localhost:{app['fePort']}", f"http://localhost:{app['bePort']}"
    for name, args in calls:
        rel = owner.get(name)
        if rel is None:
            if name not in PROGRAM_OWN_CALLS:
                rep.warn(f"parent Program.cs calls builder.Services.{name}(...), which is neither in Startup/ nor "
                         f"known to the generator: not copied (add it to gen_program / PROGRAM_OWN_CALLS)")
            continue
        if "AddDbContext<" in ix.code[rel]:
            continue                            # the generated Program.cs picks the app's own database
        if rel not in live:
            text, live[rel] = startup_gen.filter_startup_file(ix.startup[rel], keep)
            if live[rel]:
                out[rel] = text
        if name in live[rel]:
            lines.append(f"    .{name}({args})")
    for rel, text in out.items():
        if "http://localhost:5173" in text and '"http://localhost:5173", publicOrigin' not in text:
            rep.warn(f"{rel}: the CORS origin list changed shape; check the app's own origins are in it")
        # Both of the app's own origins: the Vite dev server, and the backend when it serves the built frontend.
        text = text.replace('"http://localhost:5173", publicOrigin', f'"{fe}", "{be}", publicOrigin')
        out[rel] = own_defaults(text.replace("PromptDashboard.Api", ns), app)
    everything = "\n".join(out.values())
    for must in ("AddJwtBearer(", "AddRateLimiter(", "AddCors(", "AddGuardedOutboundHttp(", "StreamTicket", "IsValidAsync("):
        if not missing and must not in everything:
            raise GenError(f"generated Startup lost {must!r}: the parent's security wiring changed or was filtered out")
    return {"files": out, "calls": lines, "missing": missing,
            "hosted": [h.split(".")[-1] for h in re.findall(r"AddHostedService<([\w.]+)>", cs_scan.strip_code(everything))],
            "policies": set(re.findall(r'\.AddPolicy\(\s*"([\w-]+)"', everything))}


def own_defaults(text: str, app: dict) -> str:
    """Parent defaults baked into code (token issuer, web address, database) -> the app's."""
    return (text.replace('"PromptDashboard"', f'"{app["jwt"]}"')
            .replace("http://localhost:5173", f"http://localhost:{app['fePort']}")
            .replace("Data Source=prompts.db", f"Data Source={app['db']}"))


def gen_seeders(ix: BackendIndex, ns: str, app: dict, files: set[str], entities: set[str],
                startup_cfg: dict, rep: Report) -> dict:
    """Seeders from the parent's DatabaseInitializer.SeedAsync.

    A `await Type.Method(db, ...)` call is kept when every entity the type
    writes is in this app — or it is forced by the manifest (app "seeders").
    Arguments other than the DbContext must be mapped by the manifest's
    startup.seederArgs (e.g. "curator.Id" -> "seedUserId"). startup.denySeeders
    and the app's "excludeSeeders" drop entries regardless.

    Returns {"files": parent files to add, "seeders": [C# statements], "needsSeedUser": bool}."""
    deny = set(startup_cfg.get("denySeeders", [])) | set(app.get("excludeSeeders", []))
    force = set(app.get("seeders", []))
    arg_map: dict[str, str] = startup_cfg.get("seederArgs", {})
    res = {"files": set(), "seeders": [], "needsSeedUser": False}
    found = startup_gen.method_body(ix.src["Data/DatabaseInitializer.cs"], "SeedAsync")
    if found is None:
        raise GenError("parent DatabaseInitializer.SeedAsync not found: the generator reads the seeders from it")
    stmts, params = found
    ctx = re.search(r"\bPromptDbContext\s+(\w+)", params)
    ctx_name = ctx.group(1) if ctx else "db"
    seen: set[str] = set()
    for st, conds in startup_gen.flatten(stmts):
        m = re.match(r"await\s+((?:\w+\.)*?)([A-Z]\w*)\.(\w+)\((.*)\)\s*;\s*$", strip_code(st.text), re.S)
        if not m:
            continue
        t, method, args = m.group(2), m.group(3), m.group(4).strip()
        if t not in ix.defs or t in deny:
            continue
        cands, _ = ix.files_for(t, "Data/DatabaseInitializer.cs")
        rel = next((c for c in cands if c not in BE_REPLACED), None)
        if rel is None:
            continue
        writes = {ent for prop, ent in ix.dbsets.items() if re.search(rf"\.\s*{re.escape(prop)}\b", ix.code[rel])}
        relevant = writes - {"User"}
        if t not in force:
            if not relevant & entities:
                continue
            if not relevant <= entities:
                if len(relevant & entities) * 2 > len(relevant):   # mostly this app's data: say so
                    rep.warn(f"seeder {t}.{method} not copied: it also writes {sorted(relevant - entities)}, "
                             f"which this app does not have (add \"seeders\": [\"{t}\"] to force it)")
                continue
        new_args, ok = [], True
        for a in [x.strip() for x in args.split(",")] if args else []:
            if a == ctx_name:
                new_args.append("context")
            elif a in arg_map:
                new_args.append(arg_map[a])
            else:
                rep.warn(f"seeder {t}.{method} not copied: argument `{a}` has no mapping in manifest startup.seederArgs")
                ok = False
        if not ok:
            continue
        # `if (curator != null)` around a call that takes curator.Id: the mapped value always exists.
        mapped = {a.split(".")[0] for a in arg_map}
        for c in conds:
            if not any(re.fullmatch(rf"if\s*\(\s*{re.escape(v)}\s*!=\s*null\s*\)", c) for v in mapped):
                rep.warn(f"parent seeder call {t}.{method} sits inside `{c}`; copied unconditionally")
        res["files"].add(rel)
        res["needsSeedUser"] = True   # seeders own their rows through the library user
        type_ns = ix.ns_of.get(rel, "").replace("PromptDashboard.Api", ns)
        res["seeders"].append(f"    await {type_ns}.{t}.{method}({', '.join(new_args)});")
        seen.add(t)
    for t in sorted(force - seen):
        rep.error(f"manifest forces seeder {t}, but the parent's startup never calls it")
    return res


DB_STEP = "@@DATABASE@@"
# Framework pipeline calls copied as they are.
PIPELINE_FRAMEWORK = {"UseCors", "UseAuthentication", "UseAuthorization", "UseRateLimiter", "MapControllers"}
# Not for an app that serves plain http on this machine.
PIPELINE_SKIP = {"UseHttpsRedirection"}


def gen_pipeline(ix: BackendIndex, ns: str, app: dict, files: set[str], startup_cfg: dict, rep: Report) -> dict:
    """The parent's HTTP pipeline (everything between Build and Run), in the
    parent's order, minus middleware for features the app doesn't have.

    Middleware (`app.UseMiddleware<T>()` and parent-defined `app.UseX(...)`) is
    kept when every parent type its file needs is in this app, or forced by the
    app's "middleware"; startup.denyMiddleware and "excludeMiddleware" drop it.
    A statement the generator doesn't recognise is reported.

    Returns {"files": parent files to add, "lines": [C#], "names": [middleware]}."""
    held = held_types(ix, files)
    deny = set(startup_cfg.get("denyMiddleware", [])) | set(app.get("excludeMiddleware", []))
    force = set(app.get("middleware", []))
    res = {"files": set(), "lines": [], "names": []}
    seen: set[str] = set()
    _calls, _before, after = startup_gen.program_calls(ix.src["Program.cs"])

    def add_parent(key: str, rel: str, line: str) -> None:
        seen.add(key)
        if key in deny:
            return
        own = {t for t, fs in ix.defs.items() if rel in fs}
        need = {t for t in ix.type_refs(ix.code[rel]) if t in ix.defs} - own - held
        if need and key not in force:
            rep.warn(f"parent middleware {key} not copied: needs {sorted(need)[:6]}, which this app does not "
                     f"have (deny it in manifest startup.denyMiddleware to silence this)")
            return
        res["files"].add(rel)
        res["names"].append(key)
        res["lines"].append(line)

    for st in startup_gen.pipeline(after):
        text = st.text.replace("PromptDashboard.Api", ns)
        code = strip_code(st.text).strip()
        if "DatabaseInitializer." in code:
            res["lines"].append(DB_STEP)
        elif "UseSwagger" in code:
            res["lines"].append(text)
        elif "MapSpaFallback" in code:
            res["lines"].append('if (!app.Environment.IsDevelopment())\n    app.MapFallbackToFile("index.html");')
        elif m := re.match(r"_ = app\.Services\.GetRequiredService<(\w+)>\(\);$", code):
            if m.group(1) in held:
                res["lines"].append(st.lead.strip().replace("\r", "") + "\n" + text if st.lead.strip() else text)
        elif m := re.match(r"app\.UseMiddleware<([\w.]+)>\(\s*\);$", code):
            name = m.group(1).split(".")[-1]
            cands, _ = ix.files_for(name, "Program.cs")
            if not cands:
                rep.warn(f"parent middleware {name} not found in the parent sources")
                continue
            out_ns = ix.ns_of.get(cands[0], "").replace("PromptDashboard.Api", ns)
            add_parent(name, cands[0], f"app.UseMiddleware<{out_ns}.{name}>();")
        elif m := re.match(r"app\.(\w+)\((.*)\);$", code, re.S):
            name, args = m.group(1), m.group(2).strip()
            rels = sorted(r for r in ix.ext_methods.get(name, ()) if r not in BE_REPLACED)
            if name == "UseForwardedHeaders":
                res["lines"].append("app.UseForwardedHeaders(SecurityServiceCollectionExtensions.BuildForwardedHeadersOptions(app.Configuration));")
            elif name in PIPELINE_FRAMEWORK:
                res["lines"].append(text)
            elif name in PIPELINE_SKIP:
                continue
            elif rels and (not args or args == "app.Environment"):
                add_parent(name, rels[0], text)
            else:
                rep.warn(f"parent pipeline call not copied, the generator doesn't know it: {text[:140]}")
        elif ".Modules." in code:
            # A self-contained module's own startup step (e.g. backup CLI, pending
            # restore); modules aren't part of generated apps.
            continue
        else:
            rep.warn(f"parent pipeline statement not copied, the generator doesn't know it: {text.splitlines()[0][:140]}")
    for k in sorted(force - seen):
        rep.error(f"manifest forces middleware {k}, but the parent's pipeline never uses it")
    order = [next((i for i, x in enumerate(res["lines"]) if x.startswith(p)), -1)
             for p in ("app.UseForwardedHeaders(", "app.UseJsonExceptionHandler(", "app.UseBaselineSecurityHeaders(",
                       "app.UseCors(", "app.UseAuthentication(", "app.UseAuthorization(", "app.UseRateLimiter(",
                       f"app.UseMiddleware<{ns}.Middleware.FrontendGuardMiddleware>", "app.MapControllers(")]
    if -1 in order or order != sorted(order) or DB_STEP not in res["lines"]:
        raise GenError(f"the parent's pipeline lost or reordered a step every app needs, found {order} "
                       "(forwarded headers, error handler, security headers, CORS, auth, rate limiter, frontend guard)")
    return res


def gen_program(ns: str, app: dict, startup: dict, pipeline: dict, seed: dict, tables: list[str],
                use_pg: bool = True) -> str:
    if use_pg:
        db_reg = f"""// SQLite by default; PostgreSQL when UsePostgreSQL=true — same switch as the parent app.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (builder.Configuration.GetValue<bool>("UsePostgreSQL") && !string.IsNullOrEmpty(connectionString))
    builder.Services.AddDbContext<PromptDbContext>(options => options.UseNpgsql(connectionString));
else
    builder.Services.AddDbContext<PromptDbContext>(options =>
        options.UseSqlite(connectionString ?? "Data Source={app['db']}"));"""
    else:
        db_reg = f"""// SQLite (this app's code has no PostgreSQL-specific parts, so it ships SQLite only).
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<PromptDbContext>(options =>
    options.UseSqlite(connectionString ?? "Data Source={app['db']}"));"""
    seed_lines = ""
    if seed["seeders"]:
        seed_lines = (
            "\n    // Seed data copied from the parent's startup (idempotent). Seeded rows are owned by a\n"
            "    // password-less, inactive library user that can never sign in.\n"
            + ("    var seedUserId = await SeedUser.EnsureAsync(context);\n"
               if any("seedUserId" in s for s in seed["seeders"]) else
               "    await SeedUser.EnsureAsync(context);\n" if seed["needsSeedUser"] else "")
            + "\n".join(seed["seeders"]) + "\n")
    db_step = f"""
// Schema: EF entities via EnsureCreated on a new database; SchemaReconciler then adds
// any table or column the model gained since the database was created (EnsureCreated
// never alters an existing database). Then the raw-SQL tables this app uses
// ({', '.join(tables) if tables else 'none'}). A failing step stops startup.
using (var scope = app.Services.CreateScope())
{{
    var context = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaBootstrap");
    await context.Database.EnsureCreatedAsync();
    await SchemaReconciler.ReconcileAsync(context, logger);
    await SchemaBootstrap.ApplyAsync(context, logger);
{seed_lines}}}
"""
    pipe = "\n".join(db_step if x == DB_STEP else x for x in pipeline["lines"])
    calls = "\n".join(startup["calls"])
    return f"""using Microsoft.EntityFrameworkCore;
using {ns}.Data;
using {ns}.Middleware;
using {ns}.Services;
using {ns}.Startup;

// Log background-thread and unobserved-task exceptions, and stop unobserved
// task faults from tearing down the process.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    Console.Error.WriteLine($"[FATAL] Unhandled exception (terminating={{e.IsTerminating}}): {{e.ExceptionObject}}");
TaskScheduler.UnobservedTaskException += (_, e) =>
{{
    Console.Error.WriteLine($"[WARN] Unobserved task exception (neutralized): {{e.Exception}}");
    e.SetObserved();
}};

var builder = WebApplication.CreateBuilder(args);

// Development: fail at startup (not on the first request that needs it) when a
// service is missing a dependency or a singleton captures a scoped service.
if (builder.Environment.IsDevelopment())
{{
    builder.Host.UseDefaultServiceProvider(o =>
    {{
        o.ValidateOnBuild = true;
        o.ValidateScopes = true;
    }});
}}

// Uploads (photos, documents) up to 100 MB — same limit as the parent app.
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 104_857_600);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{{
    o.MultipartBodyLengthLimit = 104_857_600;
    o.ValueLengthLimit = 104_857_600;
}});

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.CustomSchemaIds(t => (t.FullName ?? t.Name).Replace('+', '.')));
builder.Services.AddMemoryCache();

{db_reg}

// Startup/*.cs: the parent app's registrations, filtered to what this app has.
builder.Services
{calls};

var app = builder.Build();

{pipe}

app.Run();
"""


def prune_usings(proj: Path) -> None:
    """Drop `using X;` lines for parent namespaces no file in the app declares
    (the copied file only needed them for code it no longer has)."""
    files = {p: read(p) for p in proj.rglob("*.cs") if not ({"bin", "obj"} & set(p.relative_to(proj).parts))}
    declared = {cs_scan.file_namespace(strip_code(s)) for s in files.values()}
    declared |= {".".join(n.split(".")[:k]) for n in declared for k in range(1, len(n.split(".")) + 1)}
    roots = {proj.name, "PdfAI.API"}
    for p, s in files.items():
        new = re.sub(r"(?m)^using ([\w.]+);[ \t]*\r?\n",
                     lambda m: "" if any(m.group(1).startswith(r + ".") for r in roots)
                     and m.group(1) not in declared else m.group(0), s)
        if new != s:
            write(p, new)


def gen_csproj() -> str:
    """The parent's project file retargeted to net10.0 with framework packages
    pinned (csproj_prune.VERSION_PINS). Unused packages are pruned later by
    prune_csproj, once every post-processor has written its code."""
    return csproj_prune.retarget(read(PARENT_API / "PromptDashboard.Api.csproj"))


def prune_csproj(proj: Path, rep: Report) -> list[str]:
    csproj = next(proj.glob("*.csproj"))
    code = "\n".join(strip_code(read(p)) for p in proj.rglob("*.cs")
                     if not ({"bin", "obj"} & set(p.relative_to(proj).parts)))
    text, removed, unknown = csproj_prune.prune(read(csproj), code)
    for pkg in unknown:
        rep.warn(f"package {pkg} is not in csproj_prune.USAGE and no namespace use was found; kept — "
                 f"add it to USAGE so unused copies can be pruned")
    write(csproj, text)
    return removed


def uses_postgres(ix: BackendIndex, files: set[str]) -> bool:
    """Does the copied code itself touch Npgsql (raw NpgsqlParameter, provider checks
    by type)? If not, the app ships SQLite-only and drops the Npgsql package."""
    return any("Npgsql" in ix.code.get(f, "") for f in files)


def gen_seed_user(ns: str, user_src: str) -> str:
    extra = ""
    if re.search(r"\bReferralCode\b", user_src):
        extra = '            ReferralCode = "SEED-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),\n'
    return f"""using Microsoft.EntityFrameworkCore;
using {ns}.Models;

namespace {ns}.Data;

/// <summary>
/// Owner of the seeded library rows (persona templates, curated prompts...).
/// It has no password and is inactive, so nobody can ever sign in as it.
/// Generated by tools/standalone/extract.py.
/// </summary>
public static class SeedUser
{{
    public const string Email = "library@local.invalid";

    public static async Task<string> EnsureAsync(PromptDbContext context)
    {{
        var user = await context.Users.FirstOrDefaultAsync(u => u.Email == Email);
        if (user != null) return user.Id;
        user = new User
        {{
            Id = Guid.NewGuid().ToString(),
            Email = Email,
            Name = "Library",
            PasswordHash = null,
            CreatedAt = DateTime.UtcNow,
            LastLoginAt = DateTime.UtcNow,
            IsActive = false,
{extra}        }};
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user.Id;
    }}
}}
"""


def gen_sln(name: str) -> str:
    import uuid
    g = str(uuid.uuid5(uuid.NAMESPACE_URL, name)).upper()
    return f"""Microsoft Visual Studio Solution File, Format Version 12.00
# Visual Studio Version 17
VisualStudioVersion = 17.0.31903.59
MinimumVisualStudioVersion = 10.0.40219.1
Project("{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}") = "{name}", "{name}\\{name}.csproj", "{{{g}}}"
EndProject
Global
	GlobalSection(SolutionConfigurationPlatforms) = preSolution
		Debug|Any CPU = Debug|Any CPU
		Release|Any CPU = Release|Any CPU
	EndGlobalSection
	GlobalSection(ProjectConfigurationPlatforms) = postSolution
		{{{g}}}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
		{{{g}}}.Debug|Any CPU.Build.0 = Debug|Any CPU
		{{{g}}}.Release|Any CPU.ActiveCfg = Release|Any CPU
		{{{g}}}.Release|Any CPU.Build.0 = Release|Any CPU
	EndGlobalSection
EndGlobal
"""


CONFIG_READ_RE = re.compile(
    r"""(?:\b_?[cC]onfig(?:uration)?\s*\[\s*|\bGetValue<[^>]+>\(\s*|\bGetSection\(\s*|\bGetRequiredSection\(\s*)"""
    r'''"([A-Za-z]\w*)(?::[^"]*)?"''')
CONFIG_PATH_RE = re.compile(r'"([A-Z]\w*):[A-Z][\w:]*"')


def config_sections_read(corpus: str, loose: bool = False) -> set[str]:
    """Top-level configuration keys the code reads: config["A:B"],
    GetValue<T>("A:B"), GetSection("A"). loose=True also counts any
    "Pascal:Pascal" string (used to decide what to keep, never to warn)."""
    out = {m.group(1) for m in CONFIG_READ_RE.finditer(corpus)}
    if loose:
        out |= {m.group(1) for m in CONFIG_PATH_RE.finditer(corpus)}
    return out


# Configuration keys that are read but legitimately absent from appsettings
# (framework or environment provided).
CONFIG_BUILTIN = {"ASPNETCORE_ENVIRONMENT", "ASPNETCORE_URLS", "APP_DATA_DIR", "Kestrel", "urls", "Logging",
                  "AllowedHosts", "ConnectionStrings", "LocalMode", "AI", "Claude", "Ollama"}


def load_jsonc(text: str):
    """json.loads that also accepts // and /* */ comments and trailing commas
    (appsettings files are JSONC; the parent's example has comments)."""
    out, i, n = [], 0, len(text)
    while i < n:
        c = text[i]
        if c == '"':
            j = i + 1
            while j < n and text[j] != '"':
                j += 2 if text[j] == "\\" else 1
            out.append(text[i:j + 1])
            i = j + 1
        elif text.startswith("//", i):
            while i < n and text[i] not in "\r\n":
                i += 1
        elif text.startswith("/*", i):
            end = text.find("*/", i + 2)
            i = n if end < 0 else end + 2
        else:
            out.append(c)
            i += 1
    return json.loads(re.sub(r",(\s*[}\]])", r"\1", "".join(out)))


def gen_appsettings_example(app: dict, rep: Report | None = None, extra: dict | None = None) -> str:
    """The parent's example holding the sections this app reads. `extra` (manifest
    startup.extraSettings) documents optional sections the parent's example lacks."""
    rep = rep or Report()
    parent = {**(extra or {}), **load_jsonc(read(PARENT_API / "appsettings.example.json"))}
    keep = {"ConnectionStrings", "Jwt", "Logging", "AllowedHosts"}
    if app.get("_usePg", True):
        keep.add("UsePostgreSQL")
    corpus = app["_corpus"]
    read_keys = config_sections_read(corpus)
    loose_keys = config_sections_read(corpus, loose=True)
    for k in parent:
        if k not in keep and (k in loose_keys or re.search(rf'"{re.escape(k)}:', corpus)):
            keep.add(k)
    # Loud: a key the code reads that the parent's example doesn't document.
    for k in sorted(read_keys - set(parent) - CONFIG_BUILTIN):
        if k in {"Jwt", "FrontendGuard", "UsePostgreSQL"} or not re.match(r"[A-Z]", k):
            continue
        rep.warn(f"code reads configuration \"{k}\" but the parent's appsettings.example.json has no such "
                 f"section; it is missing from this app's example too")
    out = {k: v for k, v in parent.items() if k in keep}
    out["ConnectionStrings"] = {"DefaultConnection": f"Data Source={app['db']}"}
    if app.get("_usePg", True):
        out["UsePostgreSQL"] = False
    jwt = out.get("Jwt", {}) if isinstance(out.get("Jwt"), dict) else {}
    jwt.update({"Key": "", "Issuer": app["jwt"], "Audience": app["jwt"]})
    out["Jwt"] = jwt
    # The app's own two origins are built in; this is for anything extra.
    out["Cors"] = {"AllowedOrigins": []}
    return json.dumps(out, indent=2).replace("http://localhost:5173", f"http://localhost:{app['fePort']}")


# ─────────────────────────── frontend closure ──────────────────────────

IMPORT_RE = re.compile(
    r"""(?:import|export)\s+(?:type\s+)?(?:[\w*{}\s,]+?\s+from\s+)?['"]([^'"]+)['"]"""
    r"""|import\(\s*['"]([^'"]+)['"]\s*\)"""
)


def resolve_fe(from_rel: str, spec: str, src_root: Path) -> str | None:
    base = (src_root / from_rel).parent / spec
    for cand in [base, base.with_suffix(".ts"), base.with_suffix(".tsx"),
                 Path(str(base) + ".ts"), Path(str(base) + ".tsx"),
                 base / "index.ts", base / "index.tsx"]:
        if cand.is_file():
            return cand.resolve().relative_to(src_root.resolve()).as_posix()
    return None


def frontend_closure(pages: list[str], overrides: dict[str, str] | None = None,
                     src_root: Path | None = None) -> tuple[set[str], set[str], list[str]]:
    """Files reachable from the pages by relative imports, plus the bare npm
    packages they import. `overrides` replaces a file's text (a stub) for the
    scan, so whatever only the original imported is not pulled in."""
    src_root = src_root or (PARENT_FE / "src")
    overrides = overrides or {}
    files, bare, notes = set(), set(), []
    todo = [f"pages/{p}.tsx" if "/" not in p and not p.endswith((".tsx", ".ts")) else p for p in pages]
    while todo:
        f = todo.pop()
        if f in files:
            continue
        if f not in overrides and not (src_root / f).is_file():
            notes.append(f"frontend file not found: {f}")
            continue
        files.add(f)
        if f.endswith(".css") or f.endswith(".json"):
            continue
        text = overrides[f] if f in overrides else read(src_root / f)
        for m in IMPORT_RE.finditer(text):
            spec = m.group(1) or m.group(2)
            if spec.startswith("."):
                r = resolve_fe(f, spec, src_root)
                if r is None:
                    notes.append(f"unresolved import {spec} in {f}")
                    continue
                if r in FE_REPLACED:
                    continue
                todo.append(r)
            else:
                parts = spec.split("/")
                bare.add("/".join(parts[:2]) if spec.startswith("@") else parts[0])
    # i18n locale json files are loaded by i18n/index.ts via static imports (resolved above).
    return files, bare, notes


GAMEFIELD_3D_IMPORT = re.compile(
    r"""import\s*\{[^}]*\bGameField\b[^}]*\}\s*from\s*['"][./]+gamefield(?:/index)?['"]"""
    r"""|from\s*['"][./]+gamefield/GameField['"]""")


def app_frontend_closure(pages: list[str], src_root: Path | None = None
                         ) -> tuple[set[str], set[str], list[str], dict[str, str]]:
    """frontend_closure plus the two gamefield stubs (see the module docstring).
    Returns (files, bare packages, notes, overrides to write instead of the parent text)."""
    src_root = src_root or (PARENT_FE / "src")
    overrides = {"gamefield/AgentStage.tsx": AGENT_STAGE_STUB}
    files, bare, notes = frontend_closure(pages, overrides, src_root)
    if "gamefield/index.ts" in files:
        uses_3d = any(GAMEFIELD_3D_IMPORT.search(read(src_root / f)) for f in files
                      if not f.startswith("gamefield/") and f.endswith((".ts", ".tsx")) and f not in overrides)
        if not uses_3d:
            idx = read(src_root / "gamefield" / "index.ts")
            overrides["gamefield/index.ts"] = "".join(
                line for line in idx.splitlines(keepends=True)
                if not re.search(r"['\"]\./GameField['\"]", line))
            files, bare, notes = frontend_closure(pages, overrides, src_root)
    return files, bare, notes, overrides


def strip_dark_css(s: str) -> str:
    # Drop @media (prefers-color-scheme: dark) blocks.
    while True:
        m = re.search(r"@media[^{]*prefers-color-scheme:\s*dark[^{]*\{", s)
        if not m:
            break
        depth, k = 1, m.end()
        while k < len(s) and depth:
            depth += {"{": 1, "}": -1}.get(s[k], 0)
            k += 1
        s = s[:m.start()] + s[k:]
    # Drop simple rules whose selector mentions dark mode.
    def repl(m: re.Match) -> str:
        sel = m.group(1)
        if re.search(r"dark-mode|\.dark\b|data-theme=['\"]?dark|theme-dark", sel):
            return sel[: len(sel) - len(sel.lstrip())]
        return m.group(0)
    return re.sub(r"([^{}@]*)\{([^{}]*)\}", repl, s)


# ──────────────────────────── frontend files ───────────────────────────

def gen_app_shell(app: dict) -> str:
    nav = "\n".join(
        f"""            <NavLink to="{p['path']}" className={{({{ isActive }}) => `tm-nav-link${{isActive ? ' tm-nav-active' : ''}}`}}>
              <PhosphorIcon className="bi {p.get('icon', 'bi-grid')}" /> {p['label']}
            </NavLink>"""
        for p in app["pages"] if p.get("nav", True)
    )
    home = app["pages"][0]["path"]
    return f"""import {{ useState }} from 'react'
import type {{ ReactNode }} from 'react'
import {{ Link, NavLink, useNavigate }} from 'react-router-dom'
import PhosphorIcon from './PhosphorIcon'
import {{ isLocalMode }} from '../services/localMode'
import {{ LayoutContext, type Breadcrumb }} from './layoutContext'

// The parent app's layout context (layoutContext.ts), so the copied pages work unchanged.
export default function AppShell({{ children }}: {{ children: ReactNode }}) {{
  const [breadcrumbs, setBreadcrumbs] = useState<Breadcrumb[]>([])
  const [headerActions, setHeaderActions] = useState<ReactNode>(null)
  const navigate = useNavigate()
  const user = (() => {{
    try {{ return JSON.parse(localStorage.getItem('user') || 'null') }} catch {{ return null }}
  }})()

  const signOut = () => {{
    localStorage.removeItem('authToken')
    localStorage.removeItem('user')
    navigate('/signin')
  }}

  return (
    <LayoutContext.Provider value={{{{ setBreadcrumbs, setHeaderActions }}}}>
      <div className="tm-shell">
        <header className="tm-header">
          <Link to="{home}" className="tm-brand">
            <PhosphorIcon className="bi {app['icon']}" />
            <span>{app['title']}</span>
          </Link>
          <nav className="tm-nav">
{nav}
          </nav>
          <div className="tm-user">
            {{headerActions}}
            {{user?.name && !isLocalMode() && <span className="tm-user-name">{{user.name}}</span>}}
            {{!isLocalMode() && (
              <button className="tm-signout" onClick={{signOut}} title="Sign out">
                <PhosphorIcon className="bi bi-box-arrow-right" /> Sign out
              </button>
            )}}
          </div>
        </header>
        {{breadcrumbs.length > 0 && (
          <div className="tm-crumbs">
            {{breadcrumbs.map((c, i) => (
              <span key={{i}} className="tm-crumb">
                {{c.path ? <Link to={{c.path}}>{{c.label}}</Link> : <span>{{c.label}}</span>}}
                {{i < breadcrumbs.length - 1 && <PhosphorIcon className="bi bi-chevron-right" />}}
              </span>
            ))}}
          </div>
        )}}
        <main className="tm-main">{{children}}</main>
      </div>
    </LayoutContext.Provider>
  )
}}
"""


AUTH_LAYOUT_SHIM = """import { useLayoutEffect } from 'react'
import type { ReactNode } from 'react'
import { useLayoutControls, type Breadcrumb } from './layoutContext'

// The parent app's AuthenticatedLayout, reduced to a compatible shim: the
// standalone AppShell already renders the header and nav, so pages that wrap
// themselves in <AuthenticatedLayout> just forward their crumbs and actions.
interface AuthenticatedLayoutProps {
  children?: ReactNode
  pageTitle?: string
  breadcrumbs?: Breadcrumb[]
  headerActions?: ReactNode
}

export default function AuthenticatedLayout({ children, breadcrumbs, headerActions }: AuthenticatedLayoutProps) {
  const { setBreadcrumbs, setHeaderActions } = useLayoutControls()
  useLayoutEffect(() => {
    if (breadcrumbs) setBreadcrumbs(breadcrumbs)
    if (headerActions !== undefined) setHeaderActions(headerActions)
    return () => {
      if (breadcrumbs) setBreadcrumbs([])
      if (headerActions !== undefined) setHeaderActions(null)
    }
  }, [breadcrumbs, headerActions, setBreadcrumbs, setHeaderActions])
  return <>{children}</>
}
"""


def gen_app_tsx(app: dict, page_imports: dict[str, str]) -> str:
    imports = "\n".join(f"import {comp} from './{path[:-4]}'" for comp, path in page_imports.items())
    routes = "\n".join(
        f"      <Route path=\"{p['path']}\" element={{<RequireAuth><{p['component']} /></RequireAuth>}} />"
        for p in app["pages"] for _ in [0]
    ) + "".join(
        "\n" + "\n".join(
            f"      <Route path=\"{extra}\" element={{<RequireAuth><{p['component']} /></RequireAuth>}} />"
            for extra in p.get("extraPaths", [])
        ) for p in app["pages"] if p.get("extraPaths")
    )
    home = app["pages"][0]["path"]
    return f"""import {{ Navigate, Route, Routes }} from 'react-router-dom'
import type {{ ReactNode }} from 'react'
import AppShell from './components/AppShell'
import StandaloneSignIn from './pages/StandaloneSignIn'
{imports}

function RequireAuth({{ children }}: {{ children: ReactNode }}) {{
  const token = localStorage.getItem('authToken')
  if (!token) return <Navigate to="/signin" replace />
  return <AppShell>{{children}}</AppShell>
}}

export default function App() {{
  return (
    <Routes>
      <Route path="/signin" element={{<StandaloneSignIn />}} />
{routes}
      <Route path="*" element={{<Navigate to="{home}" replace />}} />
    </Routes>
  )
}}
"""


AGENT_STAGE_STUB = '// The Agent Stage (the floating office character and the "office, as\n// imagined" pop-up) is switched off in the desktop apps: it added nothing\n// on a desktop, and every page keeps its own controls. Pages still pass their\n// props, so this keeps the same shape and draws nothing. Colony, whose office\n// floor is the app itself, uses GameField directly and is unaffected.\nimport type { FieldAction, FieldModel } from \'./types\'\n\nexport interface AgentStageProps {\n  model: FieldModel\n  pageKey: string\n  actions?: FieldAction[]\n  height?: number\n}\n\nexport default function AgentStage(_props: AgentStageProps) {\n  return null\n}\n'


def parent_global_css(main_tsx: str) -> list[tuple[str, str]]:
    """(parent file, path in the app) of each stylesheet main.tsx imports, in order."""
    out = []
    for src in re.findall(r"^import '\./([\w./-]+\.css)'", main_tsx, re.M):
        name = {"index.css": "base.css", "EditorialTheme.css": "SuiteTheme.css"}.get(src, src.split("/")[-1])
        out.append((src, f"styles/{name}"))
    if "EditorialTheme.css" not in dict(out) or "App.css" not in dict(out):
        raise GenError(f"parent main.tsx: App.css / EditorialTheme.css not imported any more (found {[a for a, _ in out]})")
    return out


_parent_words: dict[Path, set[str]] = {}


def write_global_css(fsrc: Path, proj: Path, css_text: dict[str, str], app: dict) -> dict:
    """Write the shared stylesheets without the rules only the parent's other
    pages use. Returns {"before": bytes, "after": bytes}."""
    code = [read(p) for p in fsrc.rglob("*") if p.suffix in (".ts", ".tsx")]
    # The post-processors add their own components after this runs.
    code += [read(p) for p in TEMPLATES.glob("*.ts*")] + overlays.sources(app["slug"])
    code += [read(p) for p in proj.rglob("*.cs")]          # class names built from API values
    root = PARENT_FE / "src"
    if root not in _parent_words:
        _parent_words[root] = css_purge.words([read(p) for p in root.rglob("*") if p.suffix in (".ts", ".tsx")])
    unused = css_purge.Unused(code, _parent_words[root])
    before = after = 0
    for dest, text in css_text.items():
        kept = text if app.get("keepAllCss") else css_purge.purge(text, unused)
        before += len(text.encode())
        after += len(kept.encode())
        write(fsrc / dest, suite_theme_css(kept) if dest.endswith("SuiteTheme.css") else suite_colours(kept))
    return {"before": before, "after": after}


def gen_main_tsx(uses_i18n: bool, stylesheets: list[str]) -> str:
    css_imports = "\n".join(f"import './{x}'" for x in stylesheets)
    return f"""import {{ createRoot }} from 'react-dom/client'
import {{ BrowserRouter }} from 'react-router-dom'
import {{ GoogleOAuthProvider }} from '@react-oauth/google'
{"import './i18n/index'" if uses_i18n else ""}
// Parent app's global styles first (the copied pages rely on them), then the
// standalone shell + palette last so its tokens win.
{css_imports}
import './index.css'
import App from './App.tsx'

// The parent's default visual theme.
document.documentElement.classList.add('theme-editorial')
document.documentElement.dataset.visualTheme = 'editorial'

createRoot(document.getElementById('root')!).render(
  <GoogleOAuthProvider clientId={{import.meta.env.VITE_GOOGLE_CLIENT_ID || ''}}>
    <BrowserRouter>
      <App />
    </BrowserRouter>
  </GoogleOAuthProvider>,
)
"""


def gen_index_css(app: dict) -> str:
    s = read(TEMPLATE / "frontend" / "src" / "index.css")
    p, ph, a = app["palette"]
    s = s.replace("/* ── Design tokens (Travel Manager: sky + sunset, bold and LIGHT) ── */",
                  f"/* ── Design tokens ({app['title']}, bold and LIGHT) ── */")
    s = s.replace("--primary:         #0ea5e9;", f"--primary:         {p};")
    s = s.replace("--primary-hover:   #0284c7;", f"--primary-hover:   {ph};")
    s = s.replace("--accent:          #f97316;", f"--accent:          {a};")
    def rgb(h: str) -> str:
        h = h.lstrip("#")
        return ", ".join(str(int(h[i:i + 2], 16)) for i in (0, 2, 4))
    s = s.replace("14, 165, 233", rgb(p)).replace("249, 115, 22", rgb(a))
    s = s.replace("linear-gradient(135deg, #0ea5e9, #38bdf8)", f"linear-gradient(135deg, {p}, {ph})")
    s = s.replace("linear-gradient(135deg, #0ea5e9, #f97316)", f"linear-gradient(135deg, {p}, {a})")
    return s


def gen_package_json(app: dict, bare: set[str]) -> str:
    parent = json.loads(read(PARENT_FE / "package.json"))
    template = json.loads(read(TEMPLATE / "frontend" / "package.json"))
    deps = {}
    for pkg in sorted(set(FE_BASE_DEPS) | bare):
        if pkg in parent["dependencies"]:
            deps[pkg] = parent["dependencies"][pkg]
        elif pkg in parent.get("devDependencies", {}):
            deps[pkg] = parent["devDependencies"][pkg]
    if "three" in deps and "@types/three" in parent["dependencies"]:
        deps["@types/three"] = parent["dependencies"]["@types/three"]
    dev = dict(template["devDependencies"])
    if "d3" in deps and "@types/d3" in parent["devDependencies"]:
        dev["@types/d3"] = parent["devDependencies"]["@types/d3"]
    return json.dumps({
        "name": f"{app['slug']}-frontend",
        "private": True,
        "version": "0.0.0",
        "type": "module",
        "scripts": {"dev": "vite", "build": "tsc -b && vite build", "preview": "vite preview"},
        "dependencies": dict(sorted(deps.items())),
        "devDependencies": dict(sorted(dev.items())),
    }, indent=2)


def gen_vite(app: dict) -> str:
    return f"""import {{ defineConfig }} from 'vite'
import react from '@vitejs/plugin-react'

// strictPort: if {app['fePort']} is taken, FAIL — a silent fallback port means you test one
// server while the browser refreshes another.
export default defineConfig({{
  plugins: [react()],
  server: {{
    port: {app['fePort']},
    strictPort: true,
    proxy: {{
      '/api': {{
        target: 'http://localhost:{app['bePort']}',
        changeOrigin: true
      }}
    }}
  }}
}})
"""


def gen_index_html(app: dict) -> str:
    return f"""<!doctype html>
<html lang="en">
  <head>
    <meta charset="UTF-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <meta name="theme-color" content="{app['palette'][0]}" />
    <title>{app['title']}</title>
    <meta name="description" content="{app['blurb']}" />
    <link rel="preconnect" href="https://fonts.googleapis.com" />
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
    <link href="https://fonts.googleapis.com/css2?family=Caveat:wght@500;700&family=Patrick+Hand&display=swap" rel="stylesheet" />
  </head>
  <body>
    <div id="root"></div>
    <script type="module" src="/src/main.tsx"></script>
  </body>
</html>
"""


def gen_signin(app: dict) -> str:
    s = read(TEMPLATE / "frontend" / "src" / "pages" / "SignIn.tsx")
    s = s.replace("export default function SignIn()", "export default function StandaloneSignIn()")
    s = s.replace("Travel Manager", app["title"]).replace("bi-airplane-engines", app["icon"])
    s = s.replace("Plan any trip — and pack it from the clothes you actually own.", app["blurb"])
    s = s.replace("navigate('/travel')", f"navigate('{app['pages'][0]['path']}')")
    return s


def parent_route_map(ix: BackendIndex) -> dict[str, list[str]]:
    """API prefix -> parent controller files serving it (class-level [Route])."""
    out: dict[str, list[str]] = {}
    for f, s in ix.src.items():
        if not f.endswith("Controller.cs") or "Controllers/" not in f or f in BE_REPLACED:
            continue
        name = Path(f).stem.replace("Controller", "").lower()
        for m in re.finditer(r'\[Route\("api/([^"/]+)', s):
            lst = out.setdefault(m.group(1).replace("[controller]", name).lower(), [])
            if f not in lst:
                lst.append(f)
        # Absolute action routes, e.g. [HttpPost("/api/a2a/tasks")]
        for m in re.finditer(r'\[Http\w+\("/api/([^"/]+)', s):
            lst = out.setdefault(m.group(1).lower(), [])
            if f not in lst:
                lst.append(f)
    return out


def controllers_for(ix: BackendIndex, prefix: str, ctrls: list[str], calls: list[list[str]]) -> list[str]:
    """Which of the controllers sharing an API prefix the frontend actually calls
    (the parent splits /api/prompts over six). All of them when the calls can't
    decide it."""
    mine = [c for c in calls if c[0] == prefix]
    if len(ctrls) < 2 or not mine:
        return ctrls
    hit = []
    for f in ctrls:
        templates = contract.controller_templates(strip_code_keep_attrs(ix.src[f]), Path(f).stem.replace("Controller", ""))
        if len(contract.unserved(mine, templates)) < len({"/".join(c) for c in mine}):
            hit.append(f)
    return hit or ctrls


def fe_calls_from_parent(fe_files: set[str]) -> tuple[set[str], list[list[str]]]:
    """fe_api_prefixes and fe_full_calls, run over the parent copies before writing."""
    import tempfile
    with tempfile.TemporaryDirectory() as d:
        root = Path(d)
        for f in fe_files:
            if f.endswith((".ts", ".tsx")):
                dst = root / f
                dst.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(PARENT_FE / "src" / f, dst)
        return fe_api_prefixes(root), fe_full_calls(root)


def fe_api_prefixes(fe_root: Path) -> set[str]:
    """API prefixes the frontend calls. services/api.ts is skipped: it is the
    parent's shared helper library, and an unimported helper calls nothing."""
    out = set()
    for p in fe_root.rglob("*.ts*"):
        if p.as_posix().endswith("services/api.ts"):
            continue
        for m in re.finditer(r"""(?:api\.(?:get|post|put|patch|delete)\s*(?:<[^>]*>)?\(\s*|fetch\(\s*`\$\{[^}]+\})['"`]/([a-z0-9-]+)""", read(p)):
            out.add(m.group(1))
    # Helpers from services/api.ts count only when something imports them.
    api_ts = fe_root / "services" / "api.ts"
    if api_ts.is_file():
        helpers = {}
        for m in re.finditer(r"export\s+(?:const|async function|function)\s+(\w+)[^\n]*?\n?(?:[^\n]*\n){0,3}?[^\n]*?['`]/([a-z0-9-]+)", read(api_ts)):
            helpers[m.group(1)] = m.group(2)
        used = set()
        for p in fe_root.rglob("*.ts*"):
            if p == api_ts:
                continue
            for m in re.finditer(r"import\s*\{([^}]*)\}\s*from\s*['\"][./]+services/api['\"]", read(p)):
                used |= {x.strip().split(" as ")[0].replace("type ", "") for x in m.group(1).split(",")}
        out |= {helpers[h] for h in used if h in helpers}
    # The contract scanner also reads fetch(`${API}/api/x/...`) and string
    # concatenations, which the regex above misses.
    out |= {c[0] for c in fe_full_calls(fe_root)}
    return out


def be_route_prefixes(files: set[str], ix: BackendIndex) -> set[str]:
    out = set()
    for f in files:
        if not ("Controllers/" in f):
            continue
        s = ix.src[f]
        name = Path(f).stem.replace("Controller", "").lower()
        for m in re.finditer(r'\[Route\("api/([^"/]+)', s):
            out.add(m.group(1).replace("[controller]", name))
        for m in re.finditer(r'\[Http\w+\("/api/([^"/]+)', s):
            out.add(m.group(1))
    return out


# ──────────────────────────────── build ────────────────────────────────

# Items in an existing app folder that regeneration carries over (user state,
# not generated). Paths are relative to the app folder; "backend/*" is the
# backend project folder, whatever its name.
PRESERVE_DIRS = ["frontend/node_modules", "backend/*/uploads", "backend/*/App_Data",
                 "backend/*/prism-results", "backend/*/wwwroot/uploads", "backend/*/data/recordings"]
PRESERVE_FILE_GLOBS = ["frontend/package-lock.json", "frontend/.env", "frontend/.env.*", ".env", ".env.*",
                       "backend/*/appsettings.json", "backend/*/appsettings.*.json",
                       "backend/*/*.pem", "backend/*/*.key", "backend/*/data/knowledge-folders*.json"]
DB_SUFFIXES = (".db", ".db-shm", ".db-wal", ".db-journal", ".sqlite", ".sqlite-shm", ".sqlite-wal")
SKIP_SCAN = {"node_modules", "bin", "obj", "dist"}


def preserved_items(app_dir: Path) -> list[Path]:
    """User state inside an existing app folder (relative paths)."""
    out: list[Path] = []
    # Globs are case-insensitive on Windows; compare the last segment exactly so
    # e.g. a source folder named Data/ is never mistaken for user data.
    def exact(p: Path, pat: str) -> bool:
        last = pat.rsplit("/", 1)[-1]
        return "*" in last or p.name == last
    for pat in PRESERVE_DIRS:
        out += [p.relative_to(app_dir) for p in app_dir.glob(pat) if p.is_dir() and exact(p, pat)]
    for pat in PRESERVE_FILE_GLOBS:
        for p in app_dir.glob(pat):
            if not exact(p, pat):
                continue
            if p.is_file() and not p.name.endswith(".example.json") and not p.name.endswith(".example"):
                out.append(p.relative_to(app_dir))
    carried_dirs = {app_dir / d for d in out if (app_dir / d).is_dir()}
    for d, dirs, names in os.walk(app_dir):     # prunes node_modules & co. instead of walking them
        dirs[:] = [x for x in dirs if x not in SKIP_SCAN and Path(d, x) not in carried_dirs]
        out += [Path(d, n).relative_to(app_dir) for n in names if n.lower().endswith(DB_SUFFIXES)]
    seen, uniq = set(), []
    for r in out:
        if r not in seen:
            seen.add(r)
            uniq.append(r)
    return uniq


def _remap(rel: Path, ns: str) -> Path:
    """backend/<OldName.Api>/x -> backend/<ns>/x (the project folder may be renamed)."""
    parts = rel.parts
    if len(parts) >= 3 and parts[0] == "backend":
        return Path("backend", ns, *parts[2:])
    return rel


class SwapError(GenError):
    """The swap failed. `restored`: the old app is back exactly as it was."""

    def __init__(self, msg: str, restored: bool) -> None:
        super().__init__(msg)
        self.restored = restored


def _retry(fn, tries: int = 8):
    """Windows holds a folder for a moment after writing it (virus scanner,
    indexer): a rename then fails with "access denied" and works shortly after."""
    for k in range(tries):
        try:
            return fn()
        except OSError:
            if k == tries - 1:
                raise
            time.sleep(0.15 * 2 ** min(k, 4))


def swap_in(staging: Path, target: Path, ns: str) -> list[str]:
    """Carry user state from target into staging, then replace target with staging.

    Every step is a move that is recorded and undone, in reverse, if a later one
    fails — the old app, databases and settings included, ends up where it was.
    If even the undo fails nothing is deleted: SwapError says where things are."""
    done: list[tuple[Path, Path]] = []          # (from, to), in order

    def move(src: Path, dst: Path) -> None:
        dst.parent.mkdir(parents=True, exist_ok=True)
        _retry(lambda: os.rename(src, dst))
        done.append((src, dst))

    old = target.with_name(f".old-{target.name}-{uuid.uuid4().hex[:8]}")
    carried: list[str] = []
    try:
        if target.exists():
            for rel in preserved_items(target):
                dst = staging / _remap(rel, ns)
                if dst.exists():                # a generated file the user has their own version of
                    move(dst, staging.with_name(staging.name + "-replaced") / rel)
                move(target / rel, dst)
                carried.append(str(rel))
            try:
                _retry(lambda: os.rename(target, old), tries=4)
                done.append((target, old))
            except OSError:
                # Windows refuses to rename a folder that is some process's cwd (a
                # shell parked in it is enough). Move its contents instead.
                for child in list(target.iterdir()):
                    move(child, old / child.name)
        if target.exists():
            for child in list(staging.iterdir()):
                move(child, target / child.name)
        else:
            move(staging, target)
    except Exception as e:
        left: list[str] = []
        for src, dst in reversed(done):
            try:
                src.parent.mkdir(parents=True, exist_ok=True)
                if src.is_dir() and dst.is_dir() and not any(src.iterdir()):
                    src.rmdir()                 # re-created empty by an earlier undo
                _retry(lambda: os.rename(dst, src))
            except OSError as e2:
                left.append(f"{dst} (belongs at {src}): {e2}")
        if left:
            raise SwapError(f"{type(e).__name__}: {e}. The old app could NOT be put back completely; nothing was "
                            f"deleted. Still to move: " + "; ".join(left), restored=False) from e
        shutil.rmtree(old, ignore_errors=True)  # at most an empty shell
        raise SwapError(f"{type(e).__name__}: {e}", restored=True) from e
    for leftover_dir in (old, staging, staging.with_name(staging.name + "-replaced")):
        shutil.rmtree(leftover_dir, ignore_errors=True)
    return carried


def write_lf(p: Path, s: str) -> None:
    p.parent.mkdir(parents=True, exist_ok=True)
    with open(p, "w", encoding="utf-8", newline="\n") as f:
        f.write(s)


GITIGNORE = """# Build output
bin/
obj/
dist/
*.tsbuildinfo
node_modules/
# The SPA build the launcher's production mode copies into the backend
backend/*/wwwroot/index.html
backend/*/wwwroot/assets/

# Local configuration and secrets (appsettings.example.json is the template)
appsettings.json
appsettings.*.json
!appsettings.example.json
.env
.env.*
!.env.example
*.pem
*.key

# User data
*.db
*.db-shm
*.db-wal
*.db-journal
*.sqlite
*.sqlite-shm
*.sqlite-wal
backend/*/uploads/
backend/*/App_Data/
backend/*/prism-results/
backend/*/[Dd]ata/recordings/
backend/*/[Dd]ata/knowledge-folders*.json

# Editors
*.user
.vs/
.idea/
"""

GITATTRIBUTES = """* text=auto
*.sh text eol=lf
*.ps1 text eol=crlf
"""


def gen_start_ps1(app: dict) -> str:
    ns, title = app["namespace"], app["title"]
    return f"""#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Start {title}: the backend (Development, http://localhost:{app['bePort']}) and the
  frontend dev server (http://localhost:{app['fePort']}). Ctrl+C stops both.

.PARAMETER Local
  Local mode: no sign-in, a single owner account, this computer only.

.PARAMETER NoInstall
  Don't run npm install even if packages are missing or out of date.

.EXAMPLE
  ./start.ps1
  ./start.ps1 -Local
#>
param([switch]$Local, [switch]$NoInstall)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$be = Join-Path $root 'backend/{ns}'
$fe = Join-Path $root 'frontend'

if (-not (Test-Path (Join-Path $be 'appsettings.json'))) {{
  Copy-Item (Join-Path $be 'appsettings.example.json') (Join-Path $be 'appsettings.json')
  Write-Host 'Created backend/{ns}/appsettings.json from the example - put your AI keys there.'
}}
# Install on first run, and again when package.json changed since (a regenerated app).
$installed = Join-Path $fe 'node_modules/.package-lock.json'
if (-not $NoInstall -and (-not (Test-Path $installed) -or
    (Get-Item (Join-Path $fe 'package.json')).LastWriteTime -gt (Get-Item $installed -Force).LastWriteTime)) {{
  Push-Location $fe
  try {{ npm install }} finally {{ Pop-Location }}
}}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
if ($Local) {{ $env:LocalMode__Enabled = 'true' }}

# The launch profile binds http://localhost:{app['bePort']} in Development.
$backend = Start-Process -FilePath 'dotnet' -NoNewWindow -PassThru `
  -ArgumentList @('run', '--project', $be, '--launch-profile', '{ns}')
try {{
  Push-Location $fe
  npm run dev
}}
finally {{
  Pop-Location
  if ($backend -and -not $backend.HasExited) {{
    # dotnet run starts the app as a child process: stop the whole tree.
    if ($IsWindows -or $env:OS -eq 'Windows_NT') {{ & taskkill /PID $backend.Id /T /F | Out-Null }}
    else {{ & pkill -TERM -P $backend.Id; Stop-Process -Id $backend.Id -ErrorAction SilentlyContinue }}
  }}
}}
"""


def gen_start_sh(app: dict) -> str:
    ns, title = app["namespace"], app["title"]
    return f"""#!/usr/bin/env bash
# Start {title}: the backend (Development, http://localhost:{app['bePort']}) and the
# frontend dev server (http://localhost:{app['fePort']}). Ctrl+C stops both.
#
#   bash start.sh               normal sign-in
#   bash start.sh --local       local mode: no sign-in, this computer only
#   bash start.sh --no-install  don't run npm install
set -euo pipefail
cd "$(dirname "$0")"
BE="backend/{ns}"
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
if [ "$INSTALL" = 1 ] && {{ [ ! -f frontend/node_modules/.package-lock.json ] ||
     [ frontend/package.json -nt frontend/node_modules/.package-lock.json ]; }}; then
  (cd frontend && npm install)
fi

export ASPNETCORE_ENVIRONMENT=Development
if [ "$LOCAL" = 1 ]; then export LocalMode__Enabled=true; fi

# Job control gives the backend its own process group, so the whole tree
# (dotnet run and the app it starts) can be stopped together.
set -m
dotnet run --project "$BE" --launch-profile {ns} &
BACKEND=$!
cleanup() {{ kill -TERM -- "-$BACKEND" 2>/dev/null || kill -TERM "$BACKEND" 2>/dev/null || true; }}
trap cleanup EXIT INT TERM
(cd frontend && npm run dev)
"""


def ef_table_names(ix: BackendIndex, entities: set[str]) -> set[str]:
    out = {prop for prop, ent in ix.dbsets.items() if ent in entities}
    blocks = extract_entity_blocks(ix.src["Data/PromptDbContext.cs"])
    for ent in entities:
        for b in blocks.get(ent, []):
            out |= set(re.findall(r'ToTable\(\s*"(\w+)"', b))
    return out


def be_route_templates(proj: Path) -> list[str]:
    """Full route templates served by the generated backend (after post-processors)."""
    out: list[str] = []
    for p in proj.rglob("*.cs"):
        if {"bin", "obj"} & set(p.relative_to(proj).parts):
            continue
        s = read(p)
        if "ControllerBase" not in s and ": Controller" not in s:
            continue
        out += contract.controller_templates(strip_code_keep_attrs(s), p.stem.replace("Controller", ""))
    return sorted(set(out))


def strip_code_keep_attrs(s: str) -> str:
    """Drop comments only (route attributes live in string literals)."""
    s = re.sub(r"/\*.*?\*/", " ", s, flags=re.S)
    return re.sub(r"(?m)^\s*//[^\n]*", " ", s)


def fe_full_calls(fsrc: Path) -> list[list[str]]:
    """API calls of the generated frontend. services/api.ts helpers count only
    when another file imports them (an unimported helper calls nothing)."""
    calls: list[list[str]] = []
    api_ts = fsrc / "services" / "api.ts"
    for p in fsrc.rglob("*.ts*"):
        if p == api_ts or "node_modules" in p.parts:
            continue
        calls += contract.frontend_calls(read(p))
    if api_ts.is_file():
        s = read(api_ts)
        chunks = re.split(r"(?m)^(?=export\s)", s)
        helpers: dict[str, list[list[str]]] = {}
        for ch in chunks:
            m = re.match(r"export\s+(?:default\s+)?(?:const|let|async\s+function|function|class)\s+(\w+)", ch)
            if m:
                helpers[m.group(1)] = contract.frontend_calls(ch)
        used: set[str] = set()
        for p in fsrc.rglob("*.ts*"):
            if p == api_ts or "node_modules" in p.parts:
                continue
            for m in re.finditer(r"import\s*\{([^}]*)\}\s*from\s*['\"][./]+services/api['\"]", read(p)):
                used |= {x.strip().split(" as ")[0].replace("type ", "").strip() for x in m.group(1).split(",")}
            # `import * as X from './api'` can reach every helper.
            if re.search(r"import\s+\*\s+as\s+\w+\s+from\s*['\"][./]+services/api['\"]", read(p)):
                used |= set(helpers)
        for h in used:
            calls += helpers.get(h, [])
    return calls


SOURCE_SUFFIXES = {".cs", ".ts", ".tsx", ".css"}


def source_files(app_dir: Path) -> set[str]:
    out: set[str] = set()
    for d, dirs, names in os.walk(app_dir):
        dirs[:] = [x for x in dirs if x not in SKIP_SCAN]
        out |= {Path(d, n).relative_to(app_dir).as_posix() for n in names if Path(n).suffix in SOURCE_SUFFIXES}
    return out


def foreign_files(target: Path, staging: Path, known: set[str]) -> list[str]:
    """Source files in the existing app that the new one lacks and whose names the
    parent never had: somebody wrote them in the app folder."""
    if not target.is_dir():
        return []
    return sorted(f for f in source_files(target) - source_files(staging) if Path(f).name not in known)


# Names the generator writes, or wrote in an earlier version.
GENERATED_NAMES = {"AppData.cs", "AppShell.tsx", "ClaudeService.cs", "LocalMode.cs", "SchemaBootstrap.cs",
                   "SchemaReconciler.cs", "SchemaStatements.cs", "SeedUser.cs", "SharedControllerTypes.cs",
                   "StandaloneSignIn.tsx", "SuiteTheme.css", "localMode.ts", "vite-env.d.ts", "base.css", "Program.cs",
                   "vite.config.ts", "GlobalUsings.cs"}


def known_names(ix: BackendIndex) -> set[str]:
    """File names that come from the parent (now, or in its git history) or the generator."""
    names = set(GENERATED_NAMES) | {Path(f).name for f in ix.src} | {p.name for p in TEMPLATES.rglob("*")}
    names |= {n for _d, _dirs, ns in os.walk(PARENT_FE / "src") for n in ns}
    r = subprocess.run(["git", "-C", str(REPO), "log", "--all", "--pretty=format:", "--name-only", "--", "frontend", "backend"],
                       capture_output=True, text=True, encoding="utf-8", errors="ignore")
    return names | {Path(x).name for x in r.stdout.splitlines() if x}


def build_app(ix: BackendIndex, app: dict, out_root: Path, startup_cfg: dict, force: bool = False,
              known: set[str] | None = None) -> dict:
    slug = app["slug"]
    ns = app["namespace"]
    rep = Report()
    target = out_root / slug
    staging = out_root / f".gen-{slug}-{uuid.uuid4().hex[:8]}"
    result: dict = {"slug": slug, "ok": False, "swapped": False}
    try:
        staging.mkdir(parents=True)
        result.update(_generate(ix, app, staging, startup_cfg, rep))
        foreign = foreign_files(target, staging, known if known is not None else known_names(ix))
        if foreign:
            rep.error("this app folder holds source files the generator doesn't know, which regenerating would delete: "
                      + ", ".join(foreign[:12]) + (f" and {len(foreign) - 12} more" if len(foreign) > 12 else "")
                      + ". Keep them as an overlay (overlays.py), or delete them, then run again (--force drops them)")
    except Exception as e:  # noqa: BLE001 — any failure keeps the old app
        rep.error(f"generation failed: {type(e).__name__}: {e}")
    result["warnings"], result["errors"] = rep.warnings, rep.errors
    hard = [e for e in rep.errors if e.startswith("generation failed")]
    if rep.errors and not (force and not hard):
        shutil.rmtree(staging, ignore_errors=True)
        return result
    try:
        result["carried"] = swap_in(staging, target, ns)
        result["swapped"] = True
        result["ok"] = not rep.errors
    except SwapError as e:
        rep.error(f"swap failed ({'old app left as it was' if e.restored else 'OLD APP NOT RESTORED'}): {e}")
        result["errors"] = rep.errors
        if e.restored:      # otherwise staging may hold the user's databases and settings
            shutil.rmtree(staging, ignore_errors=True)
            shutil.rmtree(staging.with_name(staging.name + "-replaced"), ignore_errors=True)
    return result


def _generate(ix: BackendIndex, app: dict, out: Path, startup_cfg: dict, rep: Report) -> dict:
    slug = app["slug"]
    ns = app["namespace"]
    (out / "frontend").mkdir(parents=True, exist_ok=True)

    # ── backend ──
    # The frontend decides part of the backend: a page that embeds the module
    # voice assistant needs the ModuleVoice controller in this app too.
    fe_pages = [p["file"] for p in app["pages"]] + app.get("extraFrontend", []) + FE_FORCED
    fe_files, bare, fe_notes, fe_overrides = app_frontend_closure(fe_pages)
    if "components/ModuleVoiceChat.tsx" in fe_files and "ModuleVoice" not in app["controllers"]:
        app = {**app, "controllers": app["controllers"] + ["ModuleVoice"]}
    # Every API prefix the copied frontend calls gets the parent controller that
    # serves it, so no copied feature is left pointing at a missing endpoint.
    called, calls = fe_calls_from_parent(fe_files)
    route_map = parent_route_map(ix)
    pulled = []
    for prefix in sorted(called):
        for ctrl in controllers_for(ix, prefix, route_map.get(prefix, []), calls):
            key = ctrl if ctrl.startswith("PdfTools/") else Path(ctrl).stem.replace("Controller", "")
            if key not in app["controllers"] and ctrl not in app["controllers"]:
                app = {**app, "controllers": app["controllers"] + [key]}
                pulled.append(f"/{prefix} -> {Path(ctrl).name}")

    # Closure, then everything the closure implies (registrations naming
    # missing types, seeders and middleware), to a fixed point.
    extra_seeds: set[str] = set()
    startup: dict = {}
    pipeline: dict = {}
    seed: dict = {}
    for _round in range(8):
        files, entities, notes = backend_closure(ix, app, rep, sorted(extra_seeds))
        # An app that serves /api/knowledge IS the knowledge graph for itself — the
        # weaver is that controller's core function, so it stays.
        if "Controllers/KnowledgeController.cs" in files and not app.get("keepWeaver"):
            app = {**app, "keepWeaver": True}
            files, entities, notes = backend_closure(ix, app, rep, sorted(extra_seeds))
        startup = gen_startup(ix, ns, app, files, Report())
        pipeline = gen_pipeline(ix, ns, app, files, startup_cfg, Report())
        seed = gen_seeders(ix, ns, app, files, entities, startup_cfg, Report())
        need: set[str] = (pipeline["files"] | seed["files"]) - files
        for t in startup["missing"]:
            need |= {f for f in ix.defs.get(t, ()) if f not in BE_REPLACED and not f.startswith("Controllers/")} - files
        if not need - extra_seeds:
            break
        extra_seeds |= need
    else:
        rep.warn("closure did not settle after 8 rounds of registration/seeder expansion")
    # Final pass with the real report, now that the file set is stable.
    startup = gen_startup(ix, ns, app, files, rep)
    for t in sorted(startup["missing"]):
        rep.warn(f"registrations naming {t} dropped: {t} is not in this app (and could not be pulled in)")
    pipeline = gen_pipeline(ix, ns, app, files, startup_cfg, rep)
    seed = gen_seeders(ix, ns, app, files, entities, startup_cfg, rep)

    if pulled:
        notes.append("pulled in for frontend calls: " + ", ".join(pulled))
    if app.get("_lifted"):
        write(out / "backend" / ns / "Models" / "SharedControllerTypes.cs",
              gen_lifted_types(ix, ns, app["_lifted"]))
        notes.append("lifted from other controllers: " + ", ".join(app["_lifted"]))
    proj = out / "backend" / ns
    rewrites: dict[str, list[list[str]]] = startup_cfg.get("rewrites", {})
    for f in sorted(files):
        text = ix.src[f]
        for old, new in rewrites.get(f, []):
            if old not in text:
                rep.error(f"manifest startup.rewrites: {old!r} not found in {f} (parent changed?)")
            text = text.replace(old, new)
        text = own_defaults(transform_cs(text, ns, app.get("keepWeaver", False)), app)
        if f == "Models/User.cs" and "Prompt" not in entities:
            text = re.sub(r".*ICollection<Prompt>.*\n", "", text)
        write(proj / f, text)

    # Auth: the parent's, reduced to email/password (templates/), so every member
    # the copied code and Startup/ call exists. The frontend guard is the parent's own file.
    for rel in ("Services/AuthService.cs", "Controllers/AuthController.cs"):
        write(proj / rel, read(TEMPLATES / Path(rel).name).replace("__NS__", ns).replace("__JWT__", app["jwt"]))
    for rel, text in startup["files"].items():
        write(proj / rel, text)
    use_pg = uses_postgres(ix, files)
    app = {**app, "_usePg": use_pg}
    write(proj / "Data" / "PromptDbContext.cs", gen_dbcontext(ix, ns, entities))
    schema_files, tables = gen_schema(ix, ns, files, ef_table_names(ix, entities), use_pg)
    for rel, text in schema_files.items():
        write(proj / rel, text)
    # Schema evolution for existing databases (templates/SchemaReconciler.cs).
    recon = TEMPLATES / "SchemaReconciler.cs"
    if recon.is_file():
        write(proj / "Data" / "SchemaReconciler.cs", read(recon).replace("__NS__", ns))
    else:
        rep.error("templates/SchemaReconciler.cs is missing: the generated Program.cs calls it")
    if seed["seeders"]:
        write(proj / "Data" / "SeedUser.cs", gen_seed_user(ns, ix.src["Models/User.cs"]))
    write(proj / "Program.cs", gen_program(ns, app, startup, pipeline, seed, tables, use_pg))
    prune_usings(proj)
    write(proj / f"{ns}.csproj", gen_csproj())
    write(out / "backend" / f"{ns}.sln", gen_sln(ns))
    # Saved files (uploads, videos, keys) live in the app's data folder, not the program folder.
    rewrite_backend(proj)
    write(proj / "Properties" / "launchSettings.json", json.dumps({"profiles": {ns: {
        "commandName": "Project", "dotnetRunMessages": True, "launchBrowser": False,
        "applicationUrl": f"http://localhost:{app['bePort']}",
        "environmentVariables": {"ASPNETCORE_ENVIRONMENT": "Development"}}}}, indent=2))
    app["_corpus"] = "\n".join(read(p) for p in proj.rglob("*.cs"))
    write(proj / "appsettings.example.json", gen_appsettings_example(app, rep, startup_cfg.get("extraSettings")))
    # Copy parent wwwroot assets the backend reads at runtime (seed data, templates).
    for extra in app.get("copyAssets", []):
        srcp = PARENT_API / extra
        if srcp.is_dir():
            shutil.copytree(srcp, proj / extra, dirs_exist_ok=True)
        elif srcp.is_file():
            write(proj / extra, read(srcp))
        else:
            rep.error(f"manifest copyAssets: {extra} not found in the parent backend")

    # ── frontend ──
    notes += fe_notes
    for n in fe_notes:
        rep.warn(n)
    fsrc = out / "frontend" / "src"
    for f in sorted(fe_files):
        srcp = PARENT_FE / "src" / f
        if f in fe_overrides:
            write(fsrc / f, fe_overrides[f])
        # Every copied style and component gets the suite's colours (suite_theme.py).
        elif f.endswith(".css"):
            write(fsrc / f, suite_colours(strip_dark_css(read(srcp))))
        elif f.endswith((".ts", ".tsx")):
            write(fsrc / f, suite_colours(read(srcp)))
        else:
            (fsrc / f).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(srcp, fsrc / f)
    # The parent's global stylesheets (the ones its main.tsx loads), in its order.
    global_css = parent_global_css(read(PARENT_FE / "src" / "main.tsx"))
    css_text = {dest: strip_dark_css(read(PARENT_FE / "src" / src)) for src, dest in global_css}
    tokens = TEMPLATES / "tokens"
    if not tokens.is_dir():
        raise GenError(f"design tokens not found at {tokens}")
    shutil.copytree(tokens, fsrc / "styles" / "tokens", dirs_exist_ok=True)
    write(fsrc / "components" / "AppShell.tsx", gen_app_shell(app))
    write(fsrc / "components" / "AuthenticatedLayout.tsx", AUTH_LAYOUT_SHIM)
    write(fsrc / "pages" / "StandaloneSignIn.tsx", gen_signin(app))
    page_imports = {}
    for p in app["pages"]:
        page_imports.setdefault(p["component"], p["file"] if "/" in p["file"] else f"pages/{p['file']}.tsx")
    write(fsrc / "App.tsx", gen_app_tsx(app, page_imports))
    uses_i18n = any(f.startswith("i18n/") for f in fe_files)
    write(fsrc / "main.tsx", gen_main_tsx(uses_i18n, [dest for _, dest in global_css]))
    write(fsrc / "index.css", gen_index_css(app))
    # Rules for the parent's other pages are dropped from the shared stylesheets (css_purge.py).
    css_saved = write_global_css(fsrc, proj, css_text, app)
    write(fsrc / "vite-env.d.ts", '/// <reference types="vite/client" />\n')
    fe = out / "frontend"
    write(fe / "package.json", gen_package_json(app, bare))
    write(fe / "vite.config.ts", gen_vite(app))
    write(fe / "index.html", gen_index_html(app))
    for t in ["tsconfig.json", "tsconfig.app.json", "tsconfig.node.json"]:
        shutil.copyfile(PARENT_FE / t, fe / t)

    write(out / ".gitignore", GITIGNORE)
    write_lf(out / ".gitattributes", GITATTRIBUTES)
    write(out / "start.ps1", gen_start_ps1(app))
    write_lf(out / "start.sh", gen_start_sh(app))

    # README before the post-processors: they add their own sections to it.
    write(out / "README.md", gen_readme(app, files, entities, tables, startup["hosted"], notes, seed["seeders"]))

    # ── post-processors (each one failing is an error: the app is not swapped in) ──
    import ai_providers
    import local_mode
    import source_chat
    import voice_agent
    ai: dict = {"leftover": []}
    steps = [("ai_providers", lambda: ai.update(ai_providers.apply(out))),
             ("local_mode", lambda: local_mode.apply(out))]
    if slug in source_chat.SOURCE_CHAT_APPS:
        steps.append(("source_chat", lambda: source_chat.apply(out)))
    if slug in voice_agent.VOICE_AGENT_APPS:
        steps.append(("voice_agent", lambda: voice_agent.apply(out)))
    for name, fn in steps:
        try:
            r = fn()
        except Exception as e:  # noqa: BLE001 — each module has its own ApplyError
            raise GenError(f"post-processor {name} failed: {e}") from e
        if name == "local_mode" and isinstance(r, list):
            for w in r:
                rep.warn(f"local_mode: {w}")
    if ai["leftover"]:
        rep.warn("owner values left after scrub: " + "; ".join(ai["leftover"][:5]))

    # ── hand-written features that live in this app only (overlays/<slug>) ──
    overlaid = overlays.apply(out, slug) if app.get("_overlays", True) else []

    # ── project file: only the packages the final code uses ──
    removed = prune_csproj(proj, rep)

    # ── checks ──
    called = fe_api_prefixes(fsrc)
    served_prefixes = {split[0].lower() for t in be_route_templates(proj)
                       if (split := [x for x in contract.split_template(t) if x != "api"])}
    unserved_prefixes = sorted(called - served_prefixes)
    # allowUnserved (manifest startup + per app): known gaps, reported as warnings.
    allowed = set(startup_cfg.get("allowUnserved", [])) | set(app.get("allowUnserved", []))
    for u in unserved_prefixes:
        msg = f"frontend calls /api/{u}/... but no controller in this app serves that prefix"
        rep.warn(msg + " (allowed by manifest)") if f"/{u}" in allowed else rep.error(msg)
    unserved_routes = contract.unserved(fe_full_calls(fsrc), be_route_templates(proj))
    for u in unserved_routes:
        if u.split("/")[1] in unserved_prefixes:
            continue
        msg = f"frontend calls /api{u} but no action in this app has a matching route template"
        rep.warn(msg + " (allowed by manifest)") if u in allowed else rep.error(msg)
    used_policies = set(re.findall(r'EnableRateLimiting\(\s*"([^"]+)"', "\n".join(
        read(p) for p in proj.rglob("*.cs") if not ({"bin", "obj"} & set(p.relative_to(proj).parts)))))
    for pol in sorted(used_policies - startup["policies"]):
        rep.error(f"code uses rate-limit policy \"{pol}\", which the generated Startup does not define")
    if unserved_routes or unserved_prefixes:
        # Correct the README's contract line now that we know.
        bad = sorted({"/" + u for u in unserved_prefixes} | set(unserved_routes))
        readme = read(out / "README.md").replace(
            CONTRACT_OK_LINE,
            "- Frontend calls with no backend in this app (these features will error until wired): "
            + ", ".join(f"`{u}`" for u in bad))
        write(out / "README.md", readme)
    return {"beFiles": len(files), "feFiles": len(fe_files), "entities": len(entities),
            "tables": tables, "unserved": unserved_prefixes, "unservedRoutes": unserved_routes,
            "prunedPackages": removed, "postgres": use_pg, "notes": notes,
            "seeders": seed["seeders"], "middleware": pipeline["names"], "hosted": startup["hosted"],
            "cssSaved": css_saved, "overlay": overlaid}


CONTRACT_OK_LINE = "- Every API route the frontend calls has a matching backend route."


def gen_readme(app, files, entities, tables, hosted, notes, seeder_calls) -> str:
    ns = app["namespace"]
    ctrls = sorted(Path(f).stem for f in files if "Controllers/" in f)
    pages = "\n".join(f"| `{p['path']}` | {p['label']} | `{p['file']}` |" for p in app["pages"])
    seeders = [re.sub(r"^\s*await\s+([\w.]+)\(.*$", r"\1", s).split(".")[-2] for s in seeder_calls]
    pg = app.get("_usePg", True)
    overlay_line = (f"- Features written for this app only are kept in `tools/standalone/overlays/{app['slug']}` and "
                    f"re-applied on every regeneration.\n" if overlays.folder(app["slug"]) else "")
    return f"""# {app['title']}

{app['blurb']}

Standalone full stack extracted from GenPrompt by `tools/standalone/extract.py`.
The code is copied from the parent app; the only stubs are listed under
"Differences from the parent app". Regenerate with:

```bash
python tools/standalone/extract.py {app['slug']}
```

| Piece | Path | Port |
|---|---|---|
| Frontend | `frontend/` (React 19 + Vite) | **{app['fePort']}** (strictPort) |
| Backend | `backend/{ns}.sln` (.NET 10) | **{app['bePort']}** |

## Pages

| Route | Nav label | Source |
|---|---|---|
{pages}

## Backend

- Controllers: {', '.join(ctrls)}
- EF entities ({len(entities)}): {', '.join(sorted(entities)) or 'Users only'}
- Raw-SQL tables bootstrapped at startup: {', '.join(tables) or 'none (controllers self-ensure)'}
- Background services: {', '.join(hosted) or 'none'}
- Seed data: {', '.join(seeders) or 'none'}
- Database: SQLite{' (PostgreSQL with `UsePostgreSQL=true`)' if pg else ' only'}. New tables and
  columns are added to an existing database at startup (`Data/SchemaReconciler.cs`).
- {len(files)} source files copied from the parent

## Running it

Needs the .NET 10 SDK and Node.js 20+.

**One command** (backend + frontend; Ctrl+C stops both; creates
`appsettings.json` from the example on first run):

```powershell
./start.ps1            # Windows PowerShell / pwsh
./start.ps1 -Local     # local mode: no sign-in, this computer only
```

```bash
bash start.sh          # macOS / Linux
bash start.sh --local
```

**By hand** — backend (the launch profile runs it in Development on
http://localhost:{app['bePort']}):

```powershell
cd backend/{ns}
Copy-Item appsettings.example.json appsettings.json   # then fill in keys
dotnet run
```

```bash
cd backend/{ns}
cp appsettings.example.json appsettings.json   # then fill in keys
dotnet run
```

Frontend, in a second terminal:

```bash
cd frontend
npm install
npm run dev     # http://localhost:{app['fePort']}
```

**Production** (one process serving the built frontend): build the frontend,
copy `frontend/dist` into `backend/{ns}/wwwroot`, and run the backend with a
real signing key — outside Development it refuses to start without one:

```powershell
$env:Jwt__Key = "<a random secret of 32+ characters>"
dotnet run -c Release --no-launch-profile --urls http://localhost:{app['bePort']}
```

```bash
Jwt__Key="<a random secret of 32+ characters>" dotnet run -c Release --no-launch-profile --urls http://localhost:{app['bePort']}
```

The App Launcher (`launcher/`) does all of this for you, including the key.

Fresh SQLite database (`{app['db']}`) on first run — register an account through the UI.

## Differences from the parent app

- KnowledgeWeaverService (the cross-module knowledge graph) is {"kept — this app is the knowledge graph" if app.get('keepWeaver') else "removed: items are no longer mirrored into a Cosmos graph"}.
- Auth is email/password only (no Google/Microsoft OAuth, referrals, or password-reset email).
- Links to modules that live in other apps redirect to this app's home page.
- Stubbed: the Agent Stage office animation (`gamefield/AgentStage.tsx`) renders nothing{"" if app['slug'] == 'colony' else ", and the 3D office floor is not shipped"}.
{overlay_line}{CONTRACT_OK_LINE}

## Build / verify

```bash
cd backend/{ns} && dotnet build
cd frontend && npx tsc -b && npm run build
```

This app has no unit tests of its own; the generator's tests are in
`tools/standalone/tests`.
"""


def outdated_packages(fe: Path) -> list[str]:
    """Dependencies in package.json that an existing node_modules lacks, or has in
    a version the ^/~ range can't accept. [] when nothing is installed at all."""
    nm = fe / "node_modules"
    if not nm.is_dir():
        return []
    pkg = json.loads(read(fe / "package.json"))
    out = []
    for name, want in {**pkg.get("dependencies", {}), **pkg.get("devDependencies", {})}.items():
        f = nm / name / "package.json"
        if not f.is_file():
            out.append(name)
            continue
        w = [int(x) for x in re.findall(r"\d+", want)[:3]]
        h = [int(x) for x in re.findall(r"\d+", str(json.loads(read(f)).get("version", "0")))[:3]]
        same = 1 if w and w[0] > 0 and not want.startswith("~") else 2
        if h[:same] != w[:same] or h < w:
            out.append(name)
    return out


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Generate standalone apps from manifest.json.")
    ap.add_argument("slugs", nargs="*", help="apps to generate")
    ap.add_argument("--all", action="store_true", help="generate every app in the manifest")
    ap.add_argument("--list", action="store_true", help="list the manifest and exit")
    ap.add_argument("--out", type=Path, default=None,
                    help="write apps under this folder instead of the repo root")
    ap.add_argument("--parent", type=Path, default=None,
                    help="read the parent app from this folder (containing backend/ and frontend/) "
                         "instead of the repo — e.g. a `git archive` snapshot, for testing")
    ap.add_argument("--no-overlays", action="store_true",
                    help="leave out the hand-written features in overlays/ (only to rebuild an overlay; needs --out)")
    ap.add_argument("--force", action="store_true",
                    help="swap an app in even if it has check errors (never after a failed step)")
    args = ap.parse_args(argv)
    manifest = json.loads(read(MANIFEST))
    apps = {a["slug"]: a for a in manifest["apps"]}
    if args.list or (not args.slugs and not args.all):
        for a in manifest["apps"]:
            print(f"{a['slug']:28} FE {a['fePort']}  BE {a['bePort']}  {', '.join(a['controllers'])}")
        return 0
    unknown = [s for s in args.slugs if s not in apps]
    if unknown:
        print(f"unknown app(s): {', '.join(unknown)}", file=sys.stderr)
        return 2
    targets = list(apps) if args.all else args.slugs
    if args.parent:
        global PARENT_API, PARENT_FE
        PARENT_API = args.parent.resolve() / "backend" / "PromptDashboard.Api"
        PARENT_FE = args.parent.resolve() / "frontend"
        if not PARENT_API.is_dir() or not PARENT_FE.is_dir():
            print(f"--parent {args.parent}: backend/PromptDashboard.Api or frontend/ not found", file=sys.stderr)
            return 2
    if args.no_overlays:
        if not args.out:
            print("--no-overlays would drop features from the real apps: use it with --out DIR", file=sys.stderr)
            return 2
        for a in apps.values():
            a["_overlays"] = False
    out_root = (args.out or REPO).resolve()
    out_root.mkdir(parents=True, exist_ok=True)
    startup_cfg = manifest.get("startup", {})
    ix = BackendIndex()
    report = []
    failed = 0
    known = known_names(ix)
    for slug in targets:
        r = build_app(ix, apps[slug], out_root, startup_cfg, force=args.force, known=known)
        report.append(r)
        state = "ok" if r["ok"] else ("SWAPPED WITH ERRORS" if r["swapped"] else "FAILED (left unchanged)")
        print(f"{slug:28} {state:24} be={r.get('beFiles', 0):3} fe={r.get('feFiles', 0):3} "
              f"entities={r.get('entities', 0):2} tables={len(r.get('tables', [])):2} "
              f"css={r.get('cssSaved', {}).get('before', 0) // 1024}->{r.get('cssSaved', {}).get('after', 0) // 1024}KB "
              f"pruned={len(r.get('prunedPackages', []))} hosted={','.join(r.get('hosted', [])) or '-'}")
        for e in r["errors"]:
            print(f"    ERROR: {e}")
        for w in r["warnings"]:
            print(f"    warning: {w}")
        if not r["ok"]:
            failed += 1
    # A trial run (--out) keeps its report with its output.
    report_file = (HERE if out_root == REPO else out_root) / "last-run.json"
    write(report_file, json.dumps(report, indent=1))
    stale = [r["slug"] for r in report if r["swapped"] and outdated_packages(out_root / r["slug"] / "frontend")]
    if stale:
        print(f"\nRun `npm install` in frontend/ of: {', '.join(stale)} (new or newer packages; "
              f"build_all.py and the start scripts do it for you).")
    if failed:
        print(f"\n{failed} of {len(targets)} app(s) had errors (see above / {report_file}).", file=sys.stderr)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
