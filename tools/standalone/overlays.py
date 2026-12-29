#!/usr/bin/env python3
"""
Hand-written features that live in a generated app and not in the parent.

    overlays/<slug>/files/...       whole files, copied over the generated app
    overlays/<slug>/changes.patch   a unified diff of the generated files it edits

extract.py calls apply() on the finished app (after the post-processors), so an
app regenerates with its own features. A hunk whose surrounding lines are gone
raises OverlayError: the app then fails to generate and the old one stays, which
is the point — the feature must never disappear quietly.

When the parent changes under a patch, generate the app with --no-overlays into
one folder, make a second copy holding the wanted result, and rebuild both:

    python tools/standalone/overlays.py make <slug> --base DIR/<slug> --edited DIR2/<slug>
"""
from __future__ import annotations

import argparse
import difflib
import os
import re
import shutil
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
OVERLAYS = HERE / "overlays"
SKIP = {"node_modules", "bin", "obj", "dist"}
CONTEXT = 2


class OverlayError(RuntimeError):
    pass


def folder(slug: str) -> Path | None:
    d = OVERLAYS / slug
    return d if d.is_dir() else None


def sources(slug: str) -> list[str]:
    """Text of the overlay's own code (for the CSS purge: classes it uses must stay)."""
    d = folder(slug)
    if d is None:
        return []
    return [p.read_text(encoding="utf-8") for p in d.rglob("*") if p.suffix in (".ts", ".tsx", ".cs", ".patch")]


# ─────────────────────────────── patching ──────────────────────────────

_HUNK = re.compile(r"^@@ -(\d+)(?:,\d+)? \+\d+(?:,\d+)? @@")


def parse_patch(text: str) -> dict[str, list[tuple[int, list[str], list[str]]]]:
    """path -> [(line in the original, old lines, new lines)]"""
    out: dict[str, list[tuple[int, list[str], list[str]]]] = {}
    hunks: list[tuple[int, list[str], list[str]]] | None = None
    for line in text.splitlines():
        if line.startswith("--- "):
            continue
        if line.startswith("+++ b/"):
            hunks = out.setdefault(line[6:].strip(), [])
        elif m := _HUNK.match(line):
            if hunks is None:
                raise OverlayError("changes.patch: a hunk before any file header")
            hunks.append((int(m.group(1)), [], []))
        elif hunks:
            tag, body = line[:1] or " ", line[1:]
            if tag in " -":
                hunks[-1][1].append(body)
            if tag in " +":
                hunks[-1][2].append(body)
    return out


def apply_hunks(name: str, text: str, hunks: list[tuple[int, list[str], list[str]]]) -> str:
    """Each hunk is found by its content, nearest to where it used to be."""
    lines = text.split("\n")
    shift = 0
    for start, old, new in hunks:
        want = start - 1 + shift
        at = [i for i in range(len(lines) - len(old) + 1) if lines[i:i + len(old)] == old]
        if not at:
            raise OverlayError(f"{name}: the lines around this change are gone, so it can't be applied "
                               f"(parent changed; see overlays.py):\n" + "\n".join(old[:8]))
        i = min(at, key=lambda k: abs(k - want))
        lines[i:i + len(old)] = new
        shift = i + len(new) - len(old) - (start - 1)
    return "\n".join(lines)


def apply(app: Path, slug: str) -> list[str]:
    """Returns the files added or changed ([] when the app has no overlay)."""
    d = folder(slug)
    if d is None:
        return []
    done: list[str] = []
    patch = d / "changes.patch"
    if patch.is_file():
        for rel, hunks in parse_patch(patch.read_text(encoding="utf-8")).items():
            p = app / rel
            if not p.is_file():
                raise OverlayError(f"{rel}: patched by overlays/{slug} but not generated any more")
            p.write_text(apply_hunks(rel, p.read_text(encoding="utf-8"), hunks), encoding="utf-8")
            done.append(rel)
    files = d / "files"
    for p in sorted(files.rglob("*")) if files.is_dir() else []:
        if not p.is_file():
            continue
        rel = p.relative_to(files)
        dst = app / rel
        if dst.exists():
            raise OverlayError(f"{rel.as_posix()}: the generator now writes this file too; merge the two "
                               f"(turn the overlay's copy into a patch)")
        dst.parent.mkdir(parents=True, exist_ok=True)
        dst.write_text(p.read_text(encoding="utf-8"), encoding="utf-8")
        done.append(rel.as_posix())
    return done


# ──────────────────────────────── making ───────────────────────────────

def _tree(root: Path) -> dict[str, list[str]]:
    out = {}
    for d, dirs, names in os.walk(root):
        dirs[:] = [x for x in dirs if x not in SKIP]
        for n in names:
            p = Path(d, n)
            if p.suffix in (".cs", ".ts", ".tsx", ".css", ".csproj", ".json"):
                out[p.relative_to(root).as_posix()] = p.read_text(encoding="utf-8").split("\n")
    return out


def make(slug: str, base: Path, edited: Path) -> tuple[int, int]:
    a, b = _tree(base), _tree(edited)
    d = OVERLAYS / slug
    shutil.rmtree(d / "files", ignore_errors=True)
    patch: list[str] = []
    added = 0
    for rel in sorted(b):
        if rel not in a:
            dst = d / "files" / rel
            dst.parent.mkdir(parents=True, exist_ok=True)
            dst.write_text("\n".join(b[rel]), encoding="utf-8", newline="\n")
            added += 1
        elif a[rel] != b[rel]:
            patch += difflib.unified_diff(a[rel], b[rel], f"a/{rel}", f"b/{rel}", lineterm="", n=CONTEXT)
    d.mkdir(parents=True, exist_ok=True)
    (d / "changes.patch").write_text("\n".join(patch) + "\n", encoding="utf-8", newline="\n")
    return added, sum(1 for x in patch if x.startswith("+++ "))


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[1])
    sub = ap.add_subparsers(dest="cmd", required=True)
    mk = sub.add_parser("make", help="rebuild an overlay from a generated and an edited copy of an app")
    mk.add_argument("slug")
    mk.add_argument("--base", type=Path, required=True)
    mk.add_argument("--edited", type=Path, required=True)
    a = ap.parse_args()
    added, patched = make(a.slug, a.base, a.edited)
    print(f"overlays/{a.slug}: {added} file(s), {patched} patched")
    return 0


if __name__ == "__main__":
    sys.exit(main())
