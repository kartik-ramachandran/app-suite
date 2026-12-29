"""Build a standalone app's .csproj from the parent's: retarget to net10.0, pin
framework packages to 10.0.x, and drop every PackageReference the copied code
never uses.

"Uses" is decided from the copied C# (comments and strings stripped): a
package stays when one of its namespaces (or a tell-tale type/extension
method) appears. Packages this module has never heard of are KEPT and
reported, so a new parent dependency fails safe (over-included, still builds)
rather than breaking the build. This is a namespace heuristic, not Roslyn
symbol resolution.
"""
from __future__ import annotations

import re

TARGET_FRAMEWORK = "net10.0"

# Framework-ish packages the generated scaffold itself needs.
ALWAYS = {
    "Microsoft.OpenApi", "Microsoft.Bcl.Cryptography",  # SECURITY_PINS
    "Microsoft.EntityFrameworkCore.Sqlite",       # Program.cs UseSqlite
    "Microsoft.EntityFrameworkCore.Design",       # dotnet ef tooling
    "Microsoft.AspNetCore.Authentication.JwtBearer",  # Program.cs AddJwtBearer
    "Swashbuckle.AspNetCore",                     # Program.cs AddSwaggerGen
    "System.IdentityModel.Tokens.Jwt",            # scaffold AuthService issues tokens
    "BCrypt.Net-Next",                            # scaffold AuthService hashes passwords
}

# Package -> regexes over stripped C#; any hit keeps the package.
USAGE: dict[str, list[str]] = {
    "AWSSDK.BedrockRuntime": [r"\bAmazon\.BedrockRuntime\b"],
    "AWSSDK.Core": [r"(?<![\w.])Amazon(?:\.|\s*;)"],
    "Azure.AI.OpenAI": [r"\bAzure\.AI\.OpenAI\b", r"\bAzureOpenAIClient\b"],
    "OpenAI": [r"(?<![\w.])OpenAI\s*[.;]"],
    "DocumentFormat.OpenXml": [r"\bDocumentFormat\.OpenXml\b"],
    "Google.Apis.Auth": [r"\bGoogle\.Apis\b"],
    "Markdig": [r"\bMarkdig\b"],
    "HtmlSanitizer": [r"\bGanss\.Xss\b", r"\bHtmlSanitizer\b"],
    "Microsoft.AspNetCore.OpenApi": [r"\bMicrosoft\.AspNetCore\.OpenApi\b", r"\.WithOpenApi\s*\(", r"\bAddOpenApi\s*\("],
    "ModelContextProtocol": [r"\bModelContextProtocol\b"],
    # Substring on purpose: IsNpgsql(), UseNpgsql(), NpgsqlParameter all need it.
    "Npgsql.EntityFrameworkCore.PostgreSQL": [r"Npgsql"],
    "PdfSharp": [r"\bPdfSharp\b"],
    "PDFtoImage": [r"\bPDFtoImage\b"],
    "VersOne.Epub": [r"\bVersOne\.Epub\b", r"\bEpubReader\b"],
    "Azure.Storage.Blobs": [r"\bAzure\.Storage\b", r"\bBlobServiceClient\b", r"\bBlobContainerClient\b"],
    "SkiaSharp": [r"\bSkiaSharp\b", r"\bSK(?:Bitmap|Image|Canvas|Paint|Surface)\b"],
    "SkiaSharp.NativeAssets.Linux": [],
    "UglyToad.PdfPig": [r"\bUglyToad\.PdfPig\b"],
}

# Kept together: if the key stays, so do these.
COMPANIONS: dict[str, list[str]] = {
    "Azure.AI.OpenAI": ["OpenAI"],
    "AWSSDK.BedrockRuntime": ["AWSSDK.Core"],
    "SkiaSharp": ["SkiaSharp.NativeAssets.Linux"],
    "PDFtoImage": ["SkiaSharp", "SkiaSharp.NativeAssets.Linux"],
}

# Versions every app gets regardless of what the parent pins (net10 line).
VERSION_PINS: dict[str, str] = {
    "Microsoft.EntityFrameworkCore.Sqlite": "10.0.16",
    "Microsoft.EntityFrameworkCore.Design": "10.0.16",
    "Microsoft.EntityFrameworkCore.Relational": "10.0.16",
    "Microsoft.EntityFrameworkCore": "10.0.16",
    "Microsoft.AspNetCore.Authentication.JwtBearer": "10.0.16",
    "Microsoft.AspNetCore.OpenApi": "10.0.16",
    "Npgsql.EntityFrameworkCore.PostgreSQL": "10.0.4",
    "Swashbuckle.AspNetCore": "10.1.7",
    # JwtBearer 10.0.16 -> OpenIdConnect 8.19.2 -> Jwt >= 8.19.2 (lower is NU1605).
    "System.IdentityModel.Tokens.Jwt": "8.19.2",
}

# Transitive packages lifted to a patched version (NU1903 high-severity advisories
# on the versions the framework packages pull in). Added to every app.
SECURITY_PINS: dict[str, str] = {
    "Microsoft.OpenApi": "2.13.0",              # via Swashbuckle.AspNetCore
    "Microsoft.Bcl.Cryptography": "10.0.16",    # via the Azure / identity stack
}

PKG_RE = re.compile(
    r'[ \t]*<PackageReference\s+Include="([^"]+)"\s+Version="[^"]*"\s*/>[ \t]*\r?\n'
    r'|[ \t]*<PackageReference\s+Include="([^"]+)"\s+Version="[^"]*"\s*>.*?</PackageReference>[ \t]*\r?\n',
    re.S)


def package_ids(csproj: str) -> list[str]:
    return [m.group(1) or m.group(2) for m in PKG_RE.finditer(csproj)]


def retarget(csproj: str) -> str:
    """net10.0, no UserSecretsId, framework packages pinned to VERSION_PINS."""
    s = re.sub(r"\s*<UserSecretsId>.*?</UserSecretsId>", "", csproj)
    s = re.sub(r"<TargetFramework>[^<]*</TargetFramework>", f"<TargetFramework>{TARGET_FRAMEWORK}</TargetFramework>", s)
    for pkg, ver in VERSION_PINS.items():
        s = re.sub(rf'(<PackageReference\s+Include="{re.escape(pkg)}"\s+Version=")[^"]*(")', rf"\g<1>{ver}\g<2>", s)
    return s


def used_packages(packages: list[str], code: str) -> tuple[set[str], list[str]]:
    """Decide which packages the (stripped) code uses. Returns (keep, unknown):
    unknown packages are always kept, and listed so the caller can say so."""
    keep: set[str] = set()
    unknown: list[str] = []
    for pkg in packages:
        if pkg in ALWAYS:
            keep.add(pkg)
            continue
        if pkg not in USAGE:
            # Unknown: "the package id is a namespace" (AWSSDK.X -> Amazon.X) or keep and report.
            keep.add(pkg)
            ns = re.sub(r"^AWSSDK\.", "Amazon.", pkg)
            if not re.search(rf"(?<![\w.]){re.escape(ns)}\b", code):
                unknown.append(pkg)
            continue
        if any(re.search(p, code) for p in USAGE[pkg]):
            keep.add(pkg)
    changed = True
    while changed:
        changed = False
        for pkg in list(keep):
            for comp in COMPANIONS.get(pkg, []):
                if comp in packages and comp not in keep:
                    keep.add(comp)
                    changed = True
    return keep, unknown


def add_security_pins(csproj: str) -> str:
    present = set(package_ids(csproj))
    missing = {k: v for k, v in SECURITY_PINS.items() if k not in present}
    if not missing:
        return csproj
    refs = "".join(f'    <PackageReference Include="{k}" Version="{v}" />\n' for k, v in missing.items())
    block = ("  <!-- Patched versions of transitive dependencies (tools/standalone/csproj_prune.py SECURITY_PINS) -->\n"
             f"  <ItemGroup>\n{refs}  </ItemGroup>\n\n")
    return csproj.replace("</Project>", block + "</Project>", 1)


def prune(csproj: str, code: str) -> tuple[str, list[str], list[str]]:
    """Drop unused PackageReferences, add SECURITY_PINS. Returns (csproj, removed, unknown_kept)."""
    pkgs = package_ids(csproj)
    keep, unknown = used_packages(pkgs, code)
    removed: list[str] = []

    def repl(m: re.Match) -> str:
        pkg = m.group(1) or m.group(2)
        if pkg in keep:
            return m.group(0)
        removed.append(pkg)
        return ""
    s = PKG_RE.sub(repl, csproj)
    s = re.sub(r"[ \t]*<ItemGroup>\s*</ItemGroup>[ \t]*\r?\n", "", s)
    s = add_security_pins(s)
    return s, removed, unknown
