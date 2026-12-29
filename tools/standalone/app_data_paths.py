"""Files an app saves (uploads, videos, keys) go in its data folder.

The parent's code builds those paths from the program folder
(env.ContentRootPath). Installed, that folder is replaced on every update, and
Atrium's "Clear data" couldn't reach it. This rewrites those paths to
AppData.Root(env): the folder Atrium gives each app (APP_DATA_DIR, next to its
SQLite database), or the program folder when the app is run on its own.
"""
from __future__ import annotations

import re
from pathlib import Path

HELPER = '''// Where this app keeps the files it saves (uploads, videos, keys).
// Atrium passes APP_DATA_DIR: the app's own folder in Atrium's data folder,
// next to its SQLite database, so it survives updates and "Clear data" reaches
// it. Run on its own, it falls back to the program folder.
internal static class AppData
{
    public static string Root(Microsoft.Extensions.Hosting.IHostEnvironment env)
    {
        var dir = Environment.GetEnvironmentVariable("APP_DATA_DIR");
        return string.IsNullOrWhiteSpace(dir) ? env.ContentRootPath : Directory.CreateDirectory(dir).FullName;
    }
}
'''

# env.ContentRootPath / _env.ContentRootPath used to build a path for saved data.
PATTERN = re.compile(r"\b(_?env)\.ContentRootPath\b")


def rewrite_backend(api_dir: Path) -> int:
    """Rewrites saved-data paths in one backend project; returns files changed."""
    changed = 0
    for cs in api_dir.rglob("*.cs"):
        if {"bin", "obj"} & set(cs.relative_to(api_dir).parts) or cs.name == "AppData.cs":
            continue
        text = cs.read_text(encoding="utf-8")
        new = PATTERN.sub(lambda m: f"AppData.Root({m.group(1)})", text)
        if new != text:
            cs.write_text(new, encoding="utf-8")
            changed += 1
    if changed:
        (api_dir / "AppData.cs").write_text(HELPER, encoding="utf-8")
    return changed


if __name__ == "__main__":
    repo = Path(__file__).resolve().parents[2]
    for csproj in sorted(repo.glob("*/backend/*/*.csproj")):
        if csproj.parent.parent.parent.name in {"pdf-services", "signature-studio"}:
            continue
        n = rewrite_backend(csproj.parent)
        if n:
            print(f"{csproj.parent.parent.parent.name}: {n} file(s)")
