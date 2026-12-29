#!/usr/bin/env python3
"""
Give a standalone app both AI providers (Claude + Azure OpenAI) and scrub
owner-identifying values out of it.

Usage:  python tools/standalone/ai_providers.py <app-folder> [<app-folder> ...]
        (extract.py also calls apply() on every app it generates)

What it does to an app:
  1. Adds Services/ClaudeChatClient.cs (Claude behind the OpenAI ChatClient shape)
     and Services/AiChatClients.cs (the one provider switch: AI:PreferredProvider).
  2. Every place that built an Azure client directly now asks AiChatClients, so
     the same code runs on Claude or Azure depending on configuration.
  3. AzureVisionService (the shared vision/text helper) routes through the switch.
  4. Where the app has the multi-provider AIServiceManager, ClaudeService and
     OllamaService providers are generated from AzureOpenAIService; Claude is
     registered first (in Startup/ for generated apps, Program.cs otherwise).
  5. appsettings.example.json gets AI / Anthropic / AzureOpenAI sections with
     blank keys; owner hostnames, e-mail addresses and OAuth client ids are blanked.
  6. Code fallbacks that hard-code the owner's e-mail or Google client id are removed.

Idempotent: running it twice changes nothing the second time.
"""
from __future__ import annotations

import json
import os
import re
import sys
from pathlib import Path

HERE = Path(__file__).parent
TEMPLATES = HERE / "templates"

# Values that identify an owner's infrastructure or accounts. Matched anywhere.
# Add your own names, resource names or addresses, separated by "|", in the
# GENPROMPT_SCRUB_EXTRA environment variable; they are kept out of the repo.
_EXTRA = os.environ.get("GENPROMPT_SCRUB_EXTRA", "").strip()
SCRUB_VALUE = re.compile(
    r"[a-z0-9-]+\.(?:openai\.azure\.com|cognitiveservices\.azure\.com|blob\.core\.windows\.net"
    r"|azurecr\.io|azurecontainerapps\.io|azurewebsites\.net|search\.windows\.net)"
    r"|\d{10,}-[a-z0-9]{20,}\.apps\.googleusercontent\.com"
    r"|[A-Za-z0-9._%+-]+@(?:gmail|outlook|hotmail|yahoo|icloud)\.com"
    + (r"|" + _EXTRA if _EXTRA else ""),
    re.I,
)

AI_SETTINGS = {
    "AI": {"PreferredProvider": "Claude"},
    "Anthropic": {"ApiKey": "", "Model": "claude-sonnet-5-5", "MaxTokens": 8192},
    "AzureOpenAI": {"Endpoint": "", "ApiKey": "", "DeploymentName": "gpt-4o"},
    "OpenAI": {"ApiKey": "", "DefaultModel": "gpt-4o"},
    # A model running on this computer through Ollama: no key, no per-call cost.
    "Ollama": {"Enabled": False, "BaseUrl": "http://localhost:11434", "Model": "llama3.2"},
}


class ApplyError(RuntimeError):
    pass


def read(p: Path) -> str:
    return p.read_text(encoding="utf-8", errors="ignore")


def write(p: Path, s: str) -> None:
    p.write_text(s, encoding="utf-8")


def sub_once(pattern: str, repl, s: str, what: str, flags: int = 0) -> str:
    out, n = re.subn(pattern, repl, s, count=1, flags=flags)
    if n == 0:
        raise ApplyError(f"pattern not found: {what}")
    return out


# ─────────────────────────────── backend ───────────────────────────────

def find_project(app_dir: Path) -> Path:
    projs = sorted((app_dir / "backend").glob("*/*.csproj"))
    if not projs:
        raise ApplyError(f"no backend project under {app_dir}")
    return projs[0].parent


def patch_vision(proj: Path, ns: str) -> bool:
    p = proj / "Services" / "AzureVisionService.cs"
    if not p.is_file():
        return False
    s = read(p)
    if "AiChatClients" in s:
        return False
    if re.search(r"private readonly IAIService \w+;", s):
        return False        # goes through the provider manager, which Claude is registered in
    s = sub_once(r"(private readonly ILogger<AzureVisionService> _logger;)",
                 r"\1\n    private readonly IConfiguration _configuration;", s, "vision logger field")
    s = sub_once(r"(\n(\s*)_logger = logger;)", r"\1\n\2_configuration = configuration;", s, "vision ctor assign")
    s = sub_once(r"public bool IsAvailable => [^;]+;",
                 "public bool IsAvailable => AiChatClients.IsConfigured(_configuration);", s, "vision IsAvailable")
    s = sub_once(r"private ChatClient CreateClient\(\)\s*\{.*?\n    \}",
                 '/// <summary>Claude, Azure OpenAI or OpenAI — whichever AiChatClients selects.</summary>\n'
                 '    private ChatClient CreateClient() => AiChatClients.Create(_configuration, _azureDeployment, openAiModel: "gpt-4o-mini");',
                 s, "vision CreateClient", re.S)
    s = s.replace("AzureConfigured ? _azureDeployment : null",
                  '(AiChatClients.Active(_configuration) == "Azure" ? _azureDeployment : null)')
    s = s.replace("Prefers Azure OpenAI (same stack as the Invoice Agent); falls back to the OpenAI API\n/// key when Azure isn't configured.",
                  "Runs on Claude or Azure OpenAI (or the OpenAI API) as chosen by AiChatClients /\n/// AI:PreferredProvider.")
    write(p, s)
    return True


DIRECT_CLIENT = re.compile(
    r"new AzureOpenAIClient\(\s*new Uri\((\w+)!?\)\s*,\s*new AzureKeyCredential\((\w+)!?\)\s*\)\s*\.GetChatClient\(([^)]*)\)"
)


def patch_direct_clients(proj: Path) -> list[str]:
    """Controllers/services that built an Azure chat client by hand."""
    changed = []
    skip = {"AzureOpenAIService.cs", "AzureVisionService.cs", "AiChatClients.cs", "ClaudeChatClient.cs", "ClaudeService.cs"}
    for p in proj.rglob("*.cs"):
        if p.name in skip or "/obj/" in p.as_posix() or "/bin/" in p.as_posix():
            continue
        s = read(p)
        if not DIRECT_CLIENT.search(s):
            continue
        cfg = re.search(r"private readonly IConfiguration (_\w+);", s)
        if not cfg:
            raise ApplyError(f"{p.name}: builds an Azure client but has no IConfiguration field")
        c = cfg.group(1)
        pairs = {(m.group(1), m.group(2)) for m in DIRECT_CLIENT.finditer(s)}
        s = DIRECT_CLIENT.sub(lambda m: f"AiChatClients.Create({c}, {m.group(3)})", s)
        # The "is Azure configured?" guards in front of those sites now ask the switch.
        for ep, key in pairs:
            s = re.sub(rf"string\.IsNullOrEmpty\({ep}\)\s*\|\|\s*string\.IsNullOrEmpty\({key}\)",
                       f"!AiChatClients.IsConfigured({c})", s)
            s = re.sub(rf"string\.IsNullOrWhiteSpace\({ep}\)\s*\|\|\s*string\.IsNullOrWhiteSpace\({key}\)",
                       f"!AiChatClients.IsConfigured({c})", s)
        s = s.replace('"Azure OpenAI is not configured on this server."', '"No AI provider is configured on this server."')
        s = s.replace("// ── Stream Azure OpenAI ──", "// ── Stream from the configured AI provider ──")
        write(p, s)
        changed.append(p.name)
    return changed


CLAUDE_CTOR = """public ClaudeService(IConfiguration configuration, ILogger<ClaudeService> logger)
    {
        _logger = logger;
        var model = configuration["Anthropic:Model"];
        _deploymentName = string.IsNullOrWhiteSpace(model) ? ClaudeChatClient.DefaultModel : model;

        if (!ClaudeChatClient.IsConfigured(configuration))
        {
            _client = null;
            _logger.LogInformation("Claude not configured — Anthropic:ApiKey missing.");
            return;
        }

        _client = new ClaudeClient(configuration);
        _logger.LogInformation("Claude initialised with model: {Model}", _deploymentName);
    }"""


def from_azure_service(s: str, cls: str, provider: str, client: str, ctor: str) -> str:
    """AzureOpenAIService's source as another provider: same behaviour, different client."""
    s = sub_once(r"public class AzureOpenAIService : IAIService", f"public class {cls} : IAIService", s, "class decl")
    s = sub_once(r"private readonly AzureOpenAIClient\? _client;", f"private readonly {client}? _client;", s, "client field")
    s = sub_once(r"ILogger<AzureOpenAIService> _logger;", f"ILogger<{cls}> _logger;", s, "logger field")
    s = sub_once(r'public string ProviderName => "AzureOpenAI";', f'public string ProviderName => "{provider}";', s, "provider name")
    # Every constructor (configuration-bound, and per-user endpoint + key) -> the one this provider has.
    s = sub_once(r"public AzureOpenAIService\(IConfiguration configuration, ILogger<AzureOpenAIService> logger\).*?\n    \}"
                 r"(?:\s*(?:///[^\n]*\n\s*)*public AzureOpenAIService\(.*?\n    \})*",
                 lambda _: ctor, s, "ctor", re.S)
    # The Azure-only request shaping (AzureOpenAI:NewGenerationModel, max_completion_tokens opt-in) doesn't apply.
    s = s.replace("AzureChatOptions.For(", "AzureChatOptions.ForOpenAI(")
    s = re.sub(r"[ \t]*// Deployments are [^\n]*\n", "", s)
    if "AzureOpenAIService" in s or "AzureKeyCredential" in s:
        raise ApplyError(f"AzureOpenAIService changed shape: Azure-only code left in {cls}")
    return s


def write_if_new(dst: Path, text: str) -> bool:
    if dst.is_file() and read(dst) == text:
        return False
    write(dst, text)
    return True


def gen_claude_service(proj: Path) -> bool:
    src = proj / "Services" / "AzureOpenAIService.cs"
    if not src.is_file():
        return False
    s = from_azure_service(read(src), "ClaudeService", "Claude", "ClaudeClient", CLAUDE_CTOR)
    s = s.replace('"Azure OpenAI is not configured."', '"Claude is not configured."')
    s = s.replace("not supported via Azure OpenAI in this implementation", "not supported via Claude in this implementation")
    s = re.sub(r"using Azure(?:\.AI\.OpenAI)?;\r?\n", "", s)
    return write_if_new(proj / "Services" / "ClaudeService.cs",
                        "// Generated by tools/standalone/ai_providers.py from AzureOpenAIService.cs:\n"
                        "// the same IAIService implementation, running on Claude via ClaudeClient.\n" + s)


PROVIDER_ORDER = ["Claude", "AzureOpenAI", "OpenAI", "AmazonBedrock", "Ollama"]


def patch_manager(proj: Path) -> bool:
    """Put Claude first in the manager's failover order, and accept "Azure" as a
    name for the AzureOpenAI provider (what the launcher and AiChatClients call it)."""
    p = proj / "Services" / "AIServiceManager.cs"
    if not p.is_file():
        return False
    s = read(p)
    if re.search(r'"Claude"\s*=> \d', s):
        return False
    s = sub_once(r'(\n(\s*)var (preferred\w*) = configuration\["AI:PreferredProvider"\];)',
                 r'\1\n\2// "Azure" is accepted as a short name for the AzureOpenAI provider.'
                 r'\n\2if (string.Equals(\3, "Azure", StringComparison.OrdinalIgnoreCase)) \3 = "AzureOpenAI";',
                 s, "manager preferred")
    # Everything preferred ranks 0; the rest by PROVIDER_ORDER.
    s = sub_once(r'(\n(\s*))"AzureOpenAI"\s*=> \d+,(?:\s*"\w+"\s*=> \d+,)*',
                 lambda m: "".join(f'{m.group(1)}"{n}" => {k},' for k, n in enumerate(PROVIDER_ORDER, 1)), s, "manager priority")
    write(p, s)
    return True


AI_STARTUP = "Startup/AiServiceCollectionExtensions.cs"


def patch_startup(proj: Path) -> bool:
    """Generated apps: register Claude first, and Ollama as the generated
    OllamaService (always registered; it reports itself unavailable unless
    Ollama:Enabled=true)."""
    p = proj / AI_STARTUP
    if not p.is_file():
        return False
    s = read(p)
    if "ClaudeService" in s or "AIServiceManager" not in s:
        return False
    s = sub_once(r"\n(\s*)(services\.AddScoped<BedrockService>\(\);)",
                 r"\n\1services.AddScoped<ClaudeService>();\n\1\2", s, "startup Claude registration")
    if re.search(r"var ollamaEnabled = ", s):
        # Older parent: Ollama registered only when enabled.
        s = sub_once(r"\n(\s*)var ollamaEnabled = [^\n]*\n\s*if \(ollamaEnabled\)\s*\{.*?\n\1\}",
                     r"\n\1services.AddScoped<OllamaService>();", s, "startup Ollama block", re.S)
    else:
        # Current parent: Ollama is always registered, with a named HttpClient that
        # the generated OllamaService (an OpenAI-compatible client) doesn't use.
        if "services.AddScoped<OllamaService>();" not in s:
            raise ApplyError("pattern not found: startup Ollama registration")
        s = re.sub(r"\n(\s*)// A plain client on purpose:[^\n]*\n(?:\s*//[^\n]*\n)*\s*services\.AddHttpClient\(OllamaService\.HttpClientName,.*?\);\n",
                   "\n", s, count=1, flags=re.S)
    s = sub_once(r"\n(\s*)(sp\.GetRequiredService<AzureOpenAIService>\(\),)",
                 r"\n\1sp.GetRequiredService<ClaudeService>(),\n\1\2", s, "startup provider list")
    if "if (ollamaEnabled)" in s:
        s = sub_once(r"if \(ollamaEnabled\) (providers\.Add\(sp\.GetRequiredService<OllamaService>\(\)\);)", r"\1", s, "startup Ollama provider")
    s = sub_once(r"/// Providers: .*?(?=\n\s*/// </summary>)",
                 "/// Providers, in failover order: Claude, Azure OpenAI, OpenAI, Amazon Bedrock and Ollama.\n"
                 "    /// Each reports IsAvailable=false until its settings are filled in (Ollama: until\n"
                 "    /// Ollama:Enabled=true). AI:PreferredProvider moves one to the front.", s, "startup doc", re.S)
    write(p, s)
    return True


def patch_program(proj: Path) -> bool:
    p = proj / "Program.cs"
    s = read(p)
    if "ClaudeService" in s or "AddScoped<AIServiceManager>" not in s:
        return False
    s = sub_once(r"(\nbuilder\.Services\.AddScoped<AIServiceManager>\(provider =>)",
                 r"\nbuilder.Services.AddScoped<ClaudeService>();\1", s, "program manager registration")
    s = sub_once(r"(\n(\s*)var azureOpenAIService = provider\.GetRequiredService<AzureOpenAIService>\(\);)",
                 r"\n\2var claudeService = provider.GetRequiredService<ClaudeService>();\1", s, "program resolve")
    s = sub_once(r"new IAIService\[\] \{ azureOpenAIService", "new IAIService[] { claudeService, azureOpenAIService", s, "program provider array")
    write(p, s)
    return True


OLLAMA_CTOR = """public OllamaService(IConfiguration configuration, ILogger<OllamaService> logger)
    {
        _logger = logger;
        _deploymentName = AiChatClients.OllamaModel(configuration);

        if (!AiChatClients.IsOllamaEnabled(configuration))
        {
            _client = null;
            _logger.LogInformation("Ollama not enabled — set Ollama:Enabled=true to use a local model.");
            return;
        }

        _client = AiChatClients.OllamaClient(configuration);
        _logger.LogInformation("Ollama initialised with local model: {Model}", _deploymentName);
    }"""


def gen_ollama_service(proj: Path) -> bool:
    """The same IAIService as AzureOpenAIService, pointed at a local Ollama server's
    OpenAI-compatible endpoint. Replaces the parent's OllamaService, which has no
    tool calling, so the agent features work on a local model too.
    """
    src = proj / "Services" / "AzureOpenAIService.cs"
    if not src.is_file():
        return False
    s = from_azure_service(read(src), "OllamaService", "Ollama", "OpenAIClient", OLLAMA_CTOR)
    # Callers may ask for a cloud model by name (gpt-4o, a deployment); a local
    # server only has what was pulled, so it always answers with Ollama:Model.
    s = sub_once(r"=> _client!\.GetChatClient\(deploymentOverride \?\? _deploymentName\);",
                 "=> _client!.GetChatClient(_deploymentName);", s, "chat client")
    s = s.replace('"Azure OpenAI is not configured."', '"Ollama is not enabled."')
    s = s.replace("not supported via Azure OpenAI in this implementation", "not supported via Ollama in this implementation")
    s = re.sub(r"using Azure;\r?\n", "", s)
    s = re.sub(r"using Azure\.AI\.OpenAI;\r?\n", "using OpenAI;\n", s)
    return write_if_new(proj / "Services" / "OllamaService.cs",
                        "// Generated by tools/standalone/ai_providers.py from AzureOpenAIService.cs:\n"
                        "// the same IAIService implementation, running on a local Ollama model (no API key).\n" + s)


def patch_program_ollama(proj: Path) -> bool:
    p = proj / "Program.cs"
    s = read(p)
    if "AddScoped<AIServiceManager>" not in s or "GetRequiredService<OllamaService>" in s:
        return False
    if "AddScoped<OllamaService>" not in s:
        s = sub_once(r"(\nbuilder\.Services\.AddScoped<AIServiceManager>\(provider =>)",
                     r"\nbuilder.Services.AddScoped<OllamaService>();\1", s, "program ollama registration")
    s = sub_once(r"(\n(\s*)var claudeService = provider\.GetRequiredService<ClaudeService>\(\);)",
                 r"\1\n\2var ollamaService = provider.GetRequiredService<OllamaService>();", s, "program ollama resolve")
    s = sub_once(r"(new IAIService\[\] \{ claudeService[^}]*?)(\s*\})", r"\1, ollamaService\2", s, "program ollama array")
    write(p, s)
    return True


def add_templates(proj: Path, ns: str) -> None:
    for name in ["ClaudeChatClient.cs", "AiChatClients.cs"]:
        text = read(TEMPLATES / name).replace("__NS__", ns)
        dst = proj / "Services" / name
        if not dst.is_file() or read(dst) != text:
            dst.parent.mkdir(parents=True, exist_ok=True)
            write(dst, text)


def ensure_azure_packages(proj: Path) -> None:
    """AiChatClients needs Azure.AI.OpenAI; the hand-built apps already reference it."""
    csproj = next(proj.glob("*.csproj"))
    s = read(csproj)
    if 'Include="Azure.AI.OpenAI"' not in s:
        s = s.replace("</Project>", '  <ItemGroup>\n    <PackageReference Include="Azure.AI.OpenAI" Version="2.2.0-beta.4" />\n  </ItemGroup>\n</Project>')
        write(csproj, s)


# ──────────────────────────────── scrub ────────────────────────────────

def scrub_json_values(node):
    if isinstance(node, dict):
        return {k: scrub_json_values(v) for k, v in node.items()}
    if isinstance(node, list):
        return [scrub_json_values(v) for v in node if not (isinstance(v, str) and SCRUB_VALUE.search(v))]
    if isinstance(node, str) and SCRUB_VALUE.search(node):
        return ""
    return node


def fix_settings(proj: Path) -> None:
    p = proj / "appsettings.example.json"
    data = json.loads(read(p)) if p.is_file() else {}
    data = scrub_json_values(data)
    for section, defaults in AI_SETTINGS.items():
        cur = data.get(section) if isinstance(data.get(section), dict) else {}
        merged = {**defaults, **{k: v for k, v in cur.items() if v not in (None,)}}
        # Keys stay blank in the example — never carry a value through. The Azure
        # deployment name is the owner's own resource name, so it resets too.
        for k in ("ApiKey", "Endpoint"):
            if k in merged:
                merged[k] = ""
        if section == "AI":
            merged["PreferredProvider"] = defaults["PreferredProvider"]   # the parent prefers Azure
        if section == "AzureOpenAI":
            merged["DeploymentName"] = defaults["DeploymentName"]
        if section == "OpenAI" and "Models" in merged and not isinstance(merged["Models"], list):
            merged.pop("Models")
        if section == "Ollama":
            # Off in the example: a fresh copy never reaches for a local server
            # the user hasn't installed. The parent's old keys are dropped.
            merged["Enabled"] = False
            for stale in ("DefaultModel", "VisionModel", "TimeoutSeconds"):
                merged.pop(stale, None)
            merged.setdefault("Model", defaults["Model"])
        data[section] = merged
    write(p, json.dumps(data, indent=2) + "\n")


SITE = re.compile(r"https://(?:www\.)?gen-prompt\.me")


def rewrite_cs_site_links(s: str) -> str:
    """Replace gen-prompt.me URLs in C# string literals with {PublicUrl}.

    Walks real C# string tokens (regular, verbatim @"", interpolated $"" / $@"" /
    @$"", raw \"\"\"), so a URL inside a verbatim HTML template — where "" is an
    escaped quote, not a boundary — is handled correctly. A literal that gains
    the token but was not interpolated gets the $ prefix (and its braces doubled).
    """
    out, i, n, touched = [], 0, len(s), False
    while i < n:
        c = s[i]
        if c == "/" and s.startswith("//", i):
            j = s.find("\n", i); j = n if j < 0 else j
            out.append(s[i:j]); i = j; continue
        if c == "/" and s.startswith("/*", i):
            j = s.find("*/", i + 2); j = n if j < 0 else j + 2
            out.append(s[i:j]); i = j; continue
        if c == "'":  # char literal
            j = i + 1
            while j < n and s[j] != "'":
                j += 2 if s[j] == "\\" else 1
            out.append(s[i:j + 1]); i = j + 1; continue
        m = re.match(r'(\$+@?|@\$+|@)?("""|")', s[i:i + 6])
        if c in '$@"' and m and (m.group(1) or c == '"'):
            prefix, quote = m.group(1) or "", m.group(2)
            start = i + len(prefix) + len(quote)
            verbatim = "@" in prefix
            if quote == '"""':
                end = s.find('"""', start); end = n if end < 0 else end
                body, close = s[start:end], '"""'
            else:
                interp = "$" in prefix
                j = start
                while j < n:
                    if interp and s[j] == "{":
                        if j + 1 < n and s[j + 1] == "{":
                            j += 2; continue
                        # Skip the interpolation hole — it is C# code and may hold
                        # its own string literals, e.g. {(x ? "a" : y)}.
                        depth, j = 1, j + 1
                        while j < n and depth:
                            ch = s[j]
                            if ch == '"':
                                j += 1
                                while j < n and s[j] != '"':
                                    j += 2 if s[j] == "\\" else 1
                            elif ch == "{":
                                depth += 1
                            elif ch == "}":
                                depth -= 1
                            j += 1
                        continue
                    if s[j] == '"':
                        if verbatim and j + 1 < n and s[j + 1] == '"':
                            j += 2; continue
                        break
                    if s[j] == "\\" and not verbatim:
                        j += 2; continue
                    if s[j] == "\n" and not verbatim:
                        break
                    j += 1
                end, body, close = j, s[start:j], '"'
            if SITE.search(body):
                # A const can't be interpolated — there the link becomes plain text.
                line_start = s.rfind("\n", 0, i) + 1
                in_const = re.search(r"\bconst\s+string\b", s[line_start:i]) is not None
                if in_const:
                    body = SITE.sub("this app", body)
                else:
                    touched = True
                    if "$" not in prefix:
                        body = body.replace("{", "{{").replace("}", "}}")
                        prefix = "$" + prefix
                    body = SITE.sub("{PublicUrl}", body)
            out.append(prefix + quote + body + close)
            i = end + len(close); continue
        out.append(c); i += 1
    s = "".join(out)
    if touched and "string PublicUrl" not in s:
        cls = re.search(r"\n(\s*)(?:public |internal )?(?:sealed )?(?:static )?(?:partial )?class (\w+)[^{;]*\{", s)
        if cls:
            ind = cls.group(1) + "    "
            s = (s[:cls.end()]
                 + f"\n{ind}// The address this app is served from (env App__PublicUrl), used in links it sends out.\n"
                 + f"{ind}private static string PublicUrl => (Environment.GetEnvironmentVariable(\"App__PublicUrl\") ?? \"http://localhost\").TrimEnd('/');\n"
                 + s[cls.end():])
    return s


def scrub_code(app_dir: Path) -> list[str]:
    changed = []
    for p in app_dir.rglob("*"):
        if not p.is_file() or p.suffix not in (".cs", ".ts", ".tsx", ".json", ".md", ".html"):
            continue
        if any(x in p.parts for x in ("node_modules", "bin", "obj", "dist")):
            continue
        s = read(p)
        orig = s
        # C#: hard-coded owner fallbacks after ?? become empty.
        s = re.sub(r'\?\?\s*"[^"]*@(?:gmail|outlook|hotmail|yahoo|icloud)\.com"', '?? ""', s)
        # TS: a hard-coded Google OAuth client id becomes the env var.
        s = re.sub(r"(['\"])\d{10,}-[a-z0-9]{20,}\.apps\.googleusercontent\.com\1",
                   "(import.meta.env.VITE_GOOGLE_CLIENT_ID || '')" if p.suffix in (".ts", ".tsx") else '""', s)
        # Anything left that names the owner's Azure resource.
        s = re.sub(r"https?://[a-z0-9-]+\.openai\.azure\.com/?", "", s)
        # The parent's public site: every app is standalone, so links point at the
        # app's own address (App:PublicUrl on the backend, the current origin in
        # the browser) rather than gen-prompt.me.
        if p.suffix == ".cs" and "gen-prompt.me" in s:
            s = rewrite_cs_site_links(s)
            s = s.replace("gen-prompt.me", "this app")
        if p.suffix in (".ts", ".tsx") and "gen-prompt.me" in s:
            s = re.sub(r"'https://(?:www\.)?gen-prompt\.me([^']*)'", r"`${window.location.origin}\1`", s)
            s = re.sub(r"`https://(?:www\.)?gen-prompt\.me", "`${window.location.origin}", s)
            s = re.sub(r"\[GenPrompt\]\(https://(?:www\.)?gen-prompt\.me\)", "GenPrompt", s)
            s = s.replace("gen-prompt.me", "this app")
        if s != orig:
            write(p, s)
            changed.append(p.relative_to(app_dir).as_posix())
    return changed


def leftover(app_dir: Path) -> list[str]:
    hits = []
    for p in app_dir.rglob("*"):
        if not p.is_file() or p.suffix not in (".cs", ".ts", ".tsx", ".json", ".md", ".html", ".css", ".csproj"):
            continue
        if any(x in p.parts for x in ("node_modules", "bin", "obj", "dist")):
            continue
        for i, line in enumerate(read(p).splitlines(), 1):
            m = SCRUB_VALUE.search(line)
            if m:
                hits.append(f"{p.relative_to(app_dir).as_posix()}:{i}: {m.group(0)}")
    return hits


# ─────────────────────────────── readme ────────────────────────────────

README_AI = """
## AI providers

Every AI feature runs on **Claude**, **Azure OpenAI**, **OpenAI**, or a **local
model through Ollama** (no API key, nothing leaves your computer). Fill in any one
(or more) in `appsettings.json`, or set them as environment variables:

| Provider | Settings | Environment variables |
|---|---|---|
| Claude | `Anthropic:ApiKey`, `Anthropic:Model` (default `claude-sonnet-5-5`) | `Anthropic__ApiKey`, `Anthropic__Model` |
| Azure OpenAI | `AzureOpenAI:Endpoint`, `AzureOpenAI:ApiKey`, `AzureOpenAI:DeploymentName` | `AzureOpenAI__Endpoint`, `AzureOpenAI__ApiKey`, `AzureOpenAI__DeploymentName` |
| OpenAI | `OpenAI:ApiKey`, `OpenAI:DefaultModel` (default `gpt-4o`) | `OpenAI__ApiKey`, `OpenAI__DefaultModel` |
| Ollama (local) | `Ollama:Enabled` = `true`, `Ollama:BaseUrl` (default `http://localhost:11434`), `Ollama:Model` (default `llama3.2`) | `Ollama__Enabled`, `Ollama__BaseUrl`, `Ollama__Model` |

`AI:PreferredProvider` (`Claude`, `Azure`, `OpenAI` or `Ollama`) picks which one
answers when more than one is configured; otherwise the first configured of
Claude, Azure, OpenAI, Ollama is used. The switch lives in `Services/AiChatClients.cs`;
Claude calls go through `Services/ClaudeChatClient.cs` (Anthropic Messages API,
text + images + PDFs + tools + streaming).

**Running free with Ollama:** install [Ollama](https://ollama.com), run
`ollama pull llama3.2`, then set `Ollama:Enabled=true` and
`AI:PreferredProvider=Ollama`. Features that read photos need a vision model
(for example `ollama pull llama3.2-vision`, then `Ollama:Model=llama3.2-vision`).
Small local models are slower and less accurate than the cloud ones, so expect
simpler answers. Voice transcription (Whisper) still needs an OpenAI key.
"""


def fix_readme(app_dir: Path) -> None:
    p = app_dir / "README.md"
    if not p.is_file():
        return
    s = read(p)
    if "## AI providers" in s:
        start = s.index("## AI providers")
        nxt = s.find("\n## ", start + 5)
        s = s[:start] + README_AI.strip() + ("\n\n" + s[nxt + 1:] if nxt != -1 else "\n")
        write(p, s)
        return
    marker = "## Build / verify"
    s = s.replace(marker, README_AI.strip() + "\n\n" + marker, 1) if marker in s else s + "\n" + README_AI
    write(p, s)


# ──────────────────────────────── entry ────────────────────────────────

def apply(app_dir: Path) -> dict:
    app_dir = app_dir.resolve()
    proj = find_project(app_dir)
    ns = proj.name
    add_templates(proj, ns)
    ensure_azure_packages(proj)
    report = {
        "vision": patch_vision(proj, ns),
        "direct": patch_direct_clients(proj),
        "claudeService": gen_claude_service(proj),
        "ollamaService": gen_ollama_service(proj),
        "manager": patch_manager(proj),
        "startup": patch_startup(proj),
        "program": patch_program(proj),
        "programOllama": patch_program_ollama(proj),
    }
    fix_settings(proj)
    report["scrubbed"] = scrub_code(app_dir)
    fix_readme(app_dir)
    report["leftover"] = leftover(app_dir)
    return report


def main() -> None:
    bad = 0
    for arg in sys.argv[1:]:
        try:
            r = apply(Path(arg))
        except ApplyError as e:
            print(f"{arg}: FAILED — {e}")
            bad += 1
            continue
        print(f"{Path(arg).name:28} vision={'y' if r['vision'] else '-'} claudeSvc={'y' if r['claudeService'] else '-'} "
              f"ollamaSvc={'y' if r['ollamaService'] else '-'} ollamaReg={'y' if r['programOllama'] else '-'} "
              f"direct={','.join(r['direct']) or '-'} scrubbed={len(r['scrubbed'])}"
              + (f"  LEFTOVER={r['leftover'][:3]}" if r["leftover"] else ""))
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
