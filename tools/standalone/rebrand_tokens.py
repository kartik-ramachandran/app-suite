"""One-off: give the suite its own design tokens.

Renames the borrowed token set to the suite's own (`--ds-*`, styles/tokens/,
SuiteTheme.css), gives the brand teal and navy their own values, and remaps
those colours wherever they were already written into the apps. Safe to re-run.
"""
from __future__ import annotations

import re
import shutil
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
SKIP = {"node_modules", "bin", "obj", "dist", "vendor", "__pycache__"}
TEXT = {".css", ".ts", ".tsx", ".js", ".html", ".py", ".md", ".json"}

# Brand teal / navy -> the suite's own values (hex and rgb()).
HEX = {
    "#e8f8f9": "#ecf8f8", "#d1f1f2": "#d2efef", "#a3e3e6": "#a6dfe0", "#76d4d9": "#74cbcd",
    "#48c6cd": "#43b3b7", "#1ab8c0": "#1f9aa0", "#1aa0ae": "#158a92", "#1a7884": "#126f78",
    "#0c5a63": "#0f565e", "#1d515c": "#0c434a", "#0e353e": "#072b30", "#273347": "#222c3c",
    "#eafafc": "#eef9f9", "#1d2838": "#1a2230",
}
RGB = {(26, 160, 174): (21, 138, 146), (26, 120, 132): (18, 111, 120), (12, 90, 99): (15, 86, 94),
       (118, 212, 217): (116, 203, 205), (39, 51, 71): (34, 44, 60)}

WORDS = [
    ("--quantum-", "--ds-"),
    ("styles/quantum/", "styles/tokens/"), ("'./quantum/", "'./tokens/"), ('"quantum/', '"tokens/'),
    ("renderer/quantum/", "renderer/tokens/"), ("templates/quantum", "templates/tokens"),
    ('/ "quantum"', '/ "tokens"'), ('"quantum"', '"tokens"'),
    ("QuantumTheme.css", "SuiteTheme.css"), ("quantum_theme", "suite_theme"), ("apply_quantum", "apply_suite_theme"),
    ("QUANTUM_", "SUITE_"), ("quantum_colours", "suite_colours"),
    ("Quantum design system", "suite design system"), ("Quantum design tokens", "suite design tokens"),
    ("Quantum tokens", "suite tokens"), ("Quantum theme", "suite theme"), ("Quantum look", "suite look"),
    ("Quantum's", "the suite's"), ("Quantum", "Suite"), ("quantum", "tokens"),
]

def recolour(text: str) -> str:
    text = re.sub(r"#[0-9a-fA-F]{6}\b", lambda m: HEX.get(m.group(0).lower(), m.group(0)), text)
    def rgb(m):
        key = tuple(int(x) for x in m.groups())
        if key not in RGB: return m.group(0)
        head = m.group(0)[: m.group(0).index("(") + 1]
        return head + ", ".join(map(str, RGB[key]))
    return re.sub(r"rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})", rgb, text)

def files(root: Path):
    for p in root.rglob("*"):
        if p.is_file() and p.suffix in TEXT and not SKIP.intersection(p.relative_to(REPO).parts):
            yield p

def roots():
    yield REPO / "launcher"
    yield REPO / "tools" / "standalone"
    for fe in sorted(REPO.glob("*/frontend")):
        if fe.parent.name != "frontend" and (fe / "src").exists() and fe.parent.name not in {"backend"}:
            if fe.parent.name == "frontend": continue
            yield fe / "src"
    yield REPO / "pdf-services"

def main():
    # 1. Folders and file names.
    moves = [(REPO / "launcher/renderer/quantum", REPO / "launcher/renderer/tokens"),
             (REPO / "tools/standalone/templates/quantum", REPO / "tools/standalone/templates/tokens")]
    moves += [(d, d.parent / "tokens") for d in REPO.glob("*/frontend/src/styles/quantum")]
    # Copy, then remove the old folder: a running dev server keeps folders open,
    # which stops a rename on Windows (files can still be removed).
    for a, b in moves:
        if a.exists():
            shutil.copytree(a, b, dirs_exist_ok=True)
            shutil.rmtree(a, ignore_errors=True)
    for a in REPO.glob("*/frontend/src/styles/QuantumTheme.css"):
        shutil.copyfile(a, a.with_name("SuiteTheme.css"))
        a.unlink()
    for old, new in [("quantum_theme.py", "suite_theme.py"), ("apply_quantum.py", "apply_suite_theme.py")]:
        p = REPO / "tools/standalone" / old
        if p.exists(): p.rename(p.with_name(new))
    # 2. Contents.
    changed = 0
    for root in roots():
        if not root.exists(): continue
        for p in files(root):
            if p.name == "rebrand_tokens.py": continue
            t = p.read_text(encoding="utf-8", errors="strict")
            n = recolour(t)
            for a, b in WORDS: n = n.replace(a, b)
            if n != t:
                p.write_text(n, encoding="utf-8"); changed += 1
    print("files changed:", changed)

if __name__ == "__main__":
    main()
