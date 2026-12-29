"""One-off: move the existing standalone apps onto the suite theme.

New apps get it from extract.py; this brings the ones already generated (and
the three hand-built apps) in line without regenerating them. Safe to re-run.
"""
from __future__ import annotations

import shutil
import sys
from pathlib import Path

from suite_theme import SUITE_IMPORTS, SUITE_SHELL, suite_colours, suite_theme_css

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
TOKENS = HERE / "templates" / "tokens"
SKIP_DIRS = {"node_modules", "tokens", "dist"}
SHELL_MARK = "\n/* ── suite tokens over the parent's and the app's"


def sources(src: Path):
    for p in src.rglob("*"):
        if p.is_file() and p.suffix in {".css", ".ts", ".tsx"} and not SKIP_DIRS.intersection(p.relative_to(src).parts):
            yield p


def apply(app_dir: Path) -> str:
    src = app_dir / "frontend" / "src"
    main = src / "main.tsx"
    if not main.exists():
        return "skipped (no frontend)"
    styles = src / "styles"
    styles.mkdir(exist_ok=True)
    shutil.copytree(TOKENS, styles / "tokens", dirs_exist_ok=True)

    changed = 0
    for p in sources(src):
        text = p.read_text(encoding="utf-8")
        new = suite_colours(text)
        if new != text:
            p.write_text(new, encoding="utf-8")
            changed += 1

    editorial = styles / "EditorialTheme.css"
    main_text = main.read_text(encoding="utf-8")
    if editorial.exists():
        (styles / "SuiteTheme.css").write_text(suite_theme_css(editorial.read_text(encoding="utf-8")), encoding="utf-8")
        main_text = main_text.replace("import './styles/EditorialTheme.css'", "import './styles/SuiteTheme.css'")
        editorial.unlink()
        kind = "generated"
    elif (styles / "SuiteTheme.css").exists() and "// suite design system, last so it wins." not in main_text:
        # Re-run on a generated app: keep its converted editorial rules, refresh the shell.
        theme = (styles / "SuiteTheme.css").read_text(encoding="utf-8")
        cut = theme.find(SHELL_MARK)
        (styles / "SuiteTheme.css").write_text((theme[:cut] if cut >= 0 else theme) + SUITE_SHELL, encoding="utf-8")
        kind = "generated (shell refreshed)"
    else:
        # Hand-built apps: no parent CSS, so only the tokens and the shell.
        (styles / "SuiteTheme.css").write_text(SUITE_IMPORTS + SUITE_SHELL, encoding="utf-8")
        if "SuiteTheme.css" not in main_text:
            main_text = main_text.replace("import './index.css'", "import './index.css'\n// suite design system, last so it wins.\nimport './styles/SuiteTheme.css'")
        kind = "hand-built"
    if "SuiteTheme.css" not in main_text:
        raise SystemExit(f"{app_dir.name}: could not wire SuiteTheme.css into main.tsx")
    main.write_text(main_text, encoding="utf-8")
    return f"{kind}, {changed} files recoloured"


if __name__ == "__main__":
    import json
    manifest = json.loads((HERE / "manifest.json").read_text(encoding="utf-8"))
    slugs = ["travel-manager", "wardrobe-manager", "inkreel"] + [a["slug"] for a in manifest["apps"]]
    for slug in (sys.argv[1:] or slugs):
        print(f"{slug}: {apply(REPO / slug)}")
