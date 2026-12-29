"""Give every app's selects the suite dropdown look (templates/dropdowns.css).

Writes the block at the end of styles/SuiteTheme.css, or of src/app.css in the
apps without one, replacing an earlier copy. Safe to re-run.
"""
from __future__ import annotations

from pathlib import Path

from suite_theme import DROPDOWNS_CSS

REPO = Path(__file__).resolve().parents[1].parent
START, END = "/* ── dropdowns: one look for every select", "/* ── end dropdowns ── */"


def apply(css: Path) -> None:
    text = css.read_text(encoding="utf-8")
    a = text.find(START)
    if a >= 0:
        b = text.index(END, a) + len(END)
        text = text[:a].rstrip("\n") + text[b:]
    css.write_text(text.rstrip("\n") + "\n\n" + DROPDOWNS_CSS.rstrip("\n") + "\n", encoding="utf-8")


if __name__ == "__main__":
    done = []
    for app in sorted(p for p in REPO.iterdir() if (p / "frontend" / "src" / "main.tsx").exists() and p.name != "frontend"):
        src = app / "frontend" / "src"
        target = src / "styles" / "SuiteTheme.css"
        if not target.exists():
            target = src / "app.css"
        apply(target)
        done.append(f"{app.name}: {target.relative_to(app)}")
    print("\n".join(done)); print(len(done), "apps")
