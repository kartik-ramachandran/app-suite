#!/usr/bin/env python3
"""
Add "Chat with a source" (PDF / Word / YouTube, with citations) to an app.

Usage:  python tools/standalone/source_chat.py <app-folder> [<app-folder> ...]
        (extract.py calls apply() for the apps listed in SOURCE_CHAT_APPS)

What it does:
  backend   Controllers/SourceChatController.cs   (from templates/, namespace + DbContext filled in)
            csproj: YoutubeExplode (MIT), plus PdfPig / OpenXml if missing
  frontend  pages/SourceChat.tsx + SourceChat.css
            App.tsx: a /chat route behind the same sign-in guard as the app's other pages
            nav: a "Chat with a source" link next to the app's existing links

Idempotent.
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

HERE = Path(__file__).parent
TEMPLATES = HERE / "templates"

# Apps that get the feature when generated.
SOURCE_CHAT_APPS = {"study-manager", "inkreel"}

PACKAGES = {
    "YoutubeExplode": "6.6.3",
    "UglyToad.PdfPig": "1.7.0-custom-5",
    "DocumentFormat.OpenXml": "3.5.1",
}


class ApplyError(RuntimeError):
    pass


def read(p: Path) -> str:
    return p.read_text(encoding="utf-8", errors="ignore")


def write(p: Path, s: str) -> None:
    p.write_text(s, encoding="utf-8")


def backend(app: Path) -> list[str]:
    projs = sorted((app / "backend").glob("*/*.csproj"))
    if not projs:
        raise ApplyError("no backend project")
    proj = projs[0].parent
    ns = proj.name

    ctx = None
    for f in (proj / "Data").glob("*.cs"):
        m = re.search(r"public class (\w+)\s*:\s*DbContext", read(f))
        if m:
            ctx = m.group(1)
            break
    if not ctx:
        raise ApplyError("no DbContext found under Data/")

    done = []
    code = read(TEMPLATES / "SourceChatController.cs").replace("__NS__", ns).replace("__DB__", ctx)
    dst = proj / "Controllers" / "SourceChatController.cs"
    if not dst.is_file() or read(dst) != code:
        write(dst, code)
        done.append("controller")

    csproj = projs[0]
    s = read(csproj)
    adds = [f'    <PackageReference Include="{n}" Version="{v}" />' for n, v in PACKAGES.items()
            if f'Include="{n}"' not in s]
    if adds:
        s = s.replace("</Project>", "  <ItemGroup>\n" + "\n".join(adds) + "\n  </ItemGroup>\n</Project>", 1)
        write(csproj, s)
        done.append("packages:" + ",".join(a.split('"')[1] for a in adds))
    return done


def frontend(app: Path) -> list[str]:
    src = app / "frontend" / "src"
    done = []
    for name in ("SourceChat.tsx", "SourceChat.css"):
        text = read(TEMPLATES / name)
        dst = src / "pages" / name
        if not dst.is_file() or read(dst) != text:
            write(dst, text)
            done.append(name)

    # Route: copy the guard used by the app's existing protected route.
    app_tsx = src / "App.tsx"
    s = read(app_tsx)
    if 'path="/chat"' not in s:
        m = re.search(r'(\n(\s*)<Route path="/[\w-]+" element=\{<(\w+)>)<\w+ />(</\3>\} />)', s)
        if not m:
            raise ApplyError("App.tsx: no guarded route to copy")
        indent, guard = m.group(2), m.group(3)
        route = f'\n{indent}<Route path="/chat" element={{<{guard}><SourceChat /></{guard}>}} />'
        s = s[:m.end()] + route + s[m.end():]
        s = re.sub(r"(\nimport [^\n]+ from '\./pages/[^\n]+\n)", r"\1import SourceChat from './pages/SourceChat'\n", s, count=1)
        if "import SourceChat" not in s:
            raise ApplyError("App.tsx: could not add the import")
        write(app_tsx, s)
        done.append("route")

    # Nav link: after the last NavLink in the shell.
    shells = [p for p in (src / "components").glob("*.tsx") if "<NavLink" in read(p)]
    if not shells:
        raise ApplyError("no NavLink found in components/")
    shell = shells[0]
    s = read(shell)
    if 'to="/chat"' not in s:
        links = list(re.finditer(r"\n(\s*)<NavLink to=\"[^\"]+\"(.*?)</NavLink>", s, re.S))
        last = links[-1]
        indent = last.group(1)
        cls = re.search(r"className=\{[^\n]*?\}\}?>", last.group(0))
        cls_attr = cls.group(0)[:-1] if cls else ""
        link = (f'\n{indent}<NavLink to="/chat" {cls_attr}>\n'
                f'{indent}  <PhosphorIcon className="bi bi-chat-square-quote" /> Chat with a source\n'
                f'{indent}</NavLink>')
        s = s[:last.end()] + link + s[last.end():]
        write(shell, s)
        done.append(f"nav:{shell.name}")
    return done


def apply(app: Path) -> dict:
    app = app.resolve()
    return {"backend": backend(app), "frontend": frontend(app)}


def main() -> None:
    bad = 0
    for arg in sys.argv[1:]:
        try:
            r = apply(Path(arg))
            print(f"{Path(arg).name:16} backend={r['backend'] or '-'} frontend={r['frontend'] or '-'}")
        except ApplyError as e:
            print(f"{arg}: FAILED — {e}")
            bad += 1
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
