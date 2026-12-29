#!/usr/bin/env python3
"""
Add the spoken journal companion ("Talk it through") to Life Manager.

Usage:  python tools/standalone/voice_agent.py <app-folder>
        (extract.py calls apply() for the apps in VOICE_AGENT_APPS)

  backend   Controllers/LifeVoiceAgentController.cs — POST /api/lifetracker/voice-agent/reply
  frontend  components/LifeVoiceAgent.tsx + .css, placed above the recorder in the
            Voice journal panel of pages/LifeTracker.tsx

The browser listens and speaks (Web Speech API), so no audio is uploaded and no
transcription key is needed; the conversation is filed through the existing
/api/lifetracker/voice/text pipeline. Idempotent.
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

HERE = Path(__file__).parent
TEMPLATES = HERE / "templates"

VOICE_AGENT_APPS = {"life-manager"}


class ApplyError(RuntimeError):
    pass


def read(p: Path) -> str:
    return p.read_text(encoding="utf-8", errors="ignore")


def write(p: Path, s: str) -> None:
    p.write_text(s, encoding="utf-8")


def apply(app: Path) -> list[str]:
    app = app.resolve()
    proj = next((app / "backend").glob("*/*.csproj")).parent
    done = []

    code = read(TEMPLATES / "LifeVoiceAgentController.cs").replace("__NS__", proj.name)
    dst = proj / "Controllers" / "LifeVoiceAgentController.cs"
    if not dst.is_file() or read(dst) != code:
        write(dst, code)
        done.append("controller")

    comps = app / "frontend" / "src" / "components"
    for name in ("LifeVoiceAgent.tsx", "LifeVoiceAgent.css"):
        text = read(TEMPLATES / name)
        if not (comps / name).is_file() or read(comps / name) != text:
            write(comps / name, text)
            done.append(name)

    page = app / "frontend" / "src" / "pages" / "LifeTracker.tsx"
    raw = page.read_text(encoding="utf-8")
    s = raw.replace("\r\n", "\n")
    if "LifeVoiceAgent" not in s:
        s, n1 = re.subn(r"(import LifeVoiceRecorder from '\.\./components/LifeVoiceRecorder'\n)",
                        r"\1import LifeVoiceAgent from '../components/LifeVoiceAgent'\n", s, count=1)
        s, n2 = re.subn(r"(\n(\s*)const \[tab, setTab\] = useState<LifeTab>\('today'\)\n)",
                        r"\1\2// Bumped when the voice agent files an entry, so the recorder's list reloads.\n"
                        r"\2const [journalKey, setJournalKey] = useState(0)\n", s, count=1)
        s, n3 = re.subn(r"\n(\s*)<LifeVoiceRecorder onApplied=\{load\} />",
                        r"\n\1<LifeVoiceAgent onSaved={() => { setJournalKey(k => k + 1); load() }} />"
                        r"\n\1<LifeVoiceRecorder key={journalKey} onApplied={load} />", s, count=1)
        if not (n1 and n2 and n3):
            raise ApplyError("LifeTracker.tsx: anchors not found")
        if "\r\n" in raw:
            s = s.replace("\n", "\r\n")
        page.write_text(s, encoding="utf-8")
        done.append("page")
    return done


if __name__ == "__main__":
    for arg in sys.argv[1:]:
        print(Path(arg).name, apply(Path(arg)) or "unchanged")
