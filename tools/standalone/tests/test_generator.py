"""Tests for the standalone-app generator's pure functions.

Run:  python -m pytest tools/standalone/tests
"""
from __future__ import annotations

import os
import textwrap
from pathlib import Path

import pytest

import contract
import cs_scan
import csproj_prune
import css_purge
import extract
import overlays
import security_check
import smoke
import startup_gen


# ───────────────────────────── strip_code ──────────────────────────────

def test_strip_code_removes_comments_and_string_contents():
    s = 'var a = "Foo // not a comment"; // Bar\n/* Baz */ var b = 1;'
    out = cs_scan.strip_code(s)
    assert "Foo" not in out and "Bar" not in out and "Baz" not in out
    assert "var b = 1;" in out


def test_strip_code_verbatim_string_with_escaped_quotes():
    out = cs_scan.strip_code('var a = @"he said ""Widget"" twice"; Gadget g;')
    assert "Widget" not in out
    assert "Gadget g;" in out


def test_strip_code_raw_string_literals():
    s = 'var a = """\n  {"Widget": "x"} // Fake\n  """;\nvar b = new Gadget();'
    out = cs_scan.strip_code(s)
    assert "Widget" not in out and "Fake" not in out
    assert "new Gadget()" in out


def test_strip_code_interpolated_raw_string_keeps_holes():
    s = 'var a = $$"""{"k": {{Helper.Value}} }""";'
    out = cs_scan.strip_code(s)
    assert "Helper.Value" in out
    assert '"k"' not in out


def test_strip_code_interpolation_holes_are_code():
    out = cs_scan.strip_code('var s = $"{Qux.Make()} and {{Nope}} {(x ? "Inner" : "y")}";')
    assert "Qux.Make()" in out
    assert "Nope" not in out and "Inner" not in out


def test_strip_code_char_literals():
    out = cs_scan.strip_code("char q = '\"'; var w = new Widget();")
    assert "new Widget()" in out


def test_blank_code_preserves_length():
    s = 'a = "x{y}"; // }\nb = $"{c}";'
    out = cs_scan.blank_code(s)
    assert len(out) == len(s)
    assert "x{y}" not in out and "//" not in out
    assert out.index("b = ") == s.index("b = ")


# ───────────────────────────── type refs ───────────────────────────────

def test_type_refs_drops_members_and_calls():
    code = cs_scan.strip_code(textwrap.dedent("""
        public Team Team { get; set; }
        var f = new Widget { Owner = 1, Name = x.Member };
        var r = Helper.Do(Status.Active);
        var g = new Gizmo(1);
        Services.Thingy.Run();
        DoThing();
    """))
    refs = cs_scan.type_refs(code, {"Services"})
    assert {"Team", "Widget", "Helper", "Status", "Gizmo", "Thingy"} <= refs
    assert "Owner" not in refs and "Member" not in refs and "Active" not in refs
    assert "DoThing" not in refs and "Run" not in refs


def test_resolve_type_prefers_visible_namespace():
    cands = {"A/Helper.cs": "App.Alpha", "B/Helper.cs": "App.Beta"}
    files, amb = cs_scan.resolve_type("Helper", cands, "using App.Beta;\nnamespace App.Gamma;\n")
    assert files == ["B/Helper.cs"] and not amb
    files, amb = cs_scan.resolve_type("Helper", cands, "namespace App.Alpha.Sub;\n")
    assert files == ["A/Helper.cs"]
    files, amb = cs_scan.resolve_type("Helper", cands, "namespace Other;\n var x = App.Beta.Helper.Make();")
    assert files == ["B/Helper.cs"]
    files, amb = cs_scan.resolve_type("Helper", cands, "namespace Other;\n")
    assert amb and len(files) == 2


# ─────────────────────────── closure fixture ───────────────────────────

FIXTURE = {
    "Program.cs": """
        using PromptDashboard.Api.Startup;
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddControllers();
        builder.Services
            .AddAppDatabase(builder.Configuration)
            .AddAppSecurity(builder.Configuration, builder.Environment)
            .AddFeatures()
            .AddOtherModule();
        var app = builder.Build();
        await DatabaseInitializer.InitializeAsync(app.Services);
        app.UseForwardedHeaders(forwardedOptions);
        app.UseJsonExceptionHandler();
        app.UseBaselineSecurityHeaders(app.Environment);
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
        }
        else
        {
            app.UseStaticFiles();
        }
        app.UseCors(X.CorsPolicy);
        app.UseHttpsRedirection();
        app.UseMiddleware<ApiKeyAuthMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.UseMiddleware<FrontendGuardMiddleware>();
        app.UseSomethingNew(42);
        app.MapControllers();
        if (!app.Environment.IsDevelopment())
            app.MapSpaFallback();
        app.Run();
    """,
    "Startup/Database.cs": """
        namespace PromptDashboard.Api.Startup;
        public static class Database
        {
            public static IServiceCollection AddAppDatabase(this IServiceCollection services, IConfiguration config)
            {
                services.AddDbContext<PromptDbContext>(o => o.UseSqlite("x"));
                return services;
            }
        }
    """,
    "Startup/Security.cs": """
        namespace PromptDashboard.Api.Startup;
        public static class Security
        {
            public const string CorsPolicy = "p";
            public static IServiceCollection AddAppSecurity(this IServiceCollection services, ConfigurationManager config, IHostEnvironment env)
            {
                var issuer = config["Jwt:Issuer"] ?? "PromptDashboard";
                services.AddScoped<IAuthService, AuthService>();
                OutboundHttp.AddGuardedOutboundHttp(services, config);
                services.AddAuthentication("x").AddJwtBearer(o =>
                {
                    o.OnMessageReceived = c => store.TryRedeem(OneTimeCodeStore.StreamTicket, issuer);
                    o.OnTokenValidated = c => sessions.IsValidAsync(c);
                });
                services.AddRateLimiter(o => { o.AddPolicy("general", c => null); o.AddPolicy("session", c => null); });
                services.AddCors(o => o.WithOrigins(new[] { "http://localhost:5173", publicOrigin }));
                return services;
            }
        }
    """,
    "Startup/Features.cs": """
        using PromptDashboard.Api.Services;
        namespace PromptDashboard.Api.Startup;
        public static class Features
        {
            /// <summary>Feature services.</summary>
            public static IServiceCollection AddFeatures(this IServiceCollection services)
            {
                // Foo things.
                services.AddScoped<IFooService, FooService>();
                services.AddSingleton<IFooService>(sp => new FooService(sp.GetRequiredService<ReportSink>()));
                var fast = true;
                var unusedOnceBarIsGone = 1;
                if (fast)
                {
                    services.AddScoped<BarService>(sp => new BarService(unusedOnceBarIsGone));
                }
                services.AddHostedService<FooWorker>();
                return services;
            }

            /// <summary>Only for a module Foo doesn't have.</summary>
            public static IServiceCollection AddOtherModule(this IServiceCollection services)
            {
                services.AddScoped<BarService>();
                return services;
            }
        }
    """,
    "Data/DatabaseInitializer.cs": """
        namespace PromptDashboard.Api.Data;
        public static class DatabaseInitializer
        {
            private static async Task SeedAsync(PromptDbContext db, IConfiguration config, CancellationToken ct)
            {
                await DatabaseSeeder.SeedAdminUserAsync(db);
                await FooSeeder.SeedAsync(db);
                var curator = await db.Users.FirstOrDefaultAsync(ct);
                if (curator != null)
                    await FooOwnerSeeder.SeedAsync(db, curator.Id);
            }
        }
    """,
    "Middleware/SecurityMiddleware.cs": """
        namespace PromptDashboard.Api.Middleware;
        public static class SecurityHeaders
        {
            public static IApplicationBuilder UseBaselineSecurityHeaders(this IApplicationBuilder app, IHostEnvironment env) => app;
            public static IApplicationBuilder UseJsonExceptionHandler(this IApplicationBuilder app) => app;
        }
    """,
    "Middleware/FrontendGuardMiddleware.cs": "namespace PromptDashboard.Api.Middleware;\npublic class FrontendGuardMiddleware { }",
    "Services/Security/OneTimeCodeStore.cs": "namespace PromptDashboard.Api.Services.Security;\npublic class OneTimeCodeStore { }",
    "Services/Security/OutboundHttp.cs": "namespace PromptDashboard.Api.Services.Security;\npublic static class OutboundHttp { public static void AddGuardedOutboundHttp(IServiceCollection s, IConfiguration c) { } }",
    "Services/Security/SignedMediaUrls.cs": "namespace PromptDashboard.Api.Services.Security;\npublic class SignedMediaUrls { }",
    "Services/Security/UserSessionValidator.cs": "namespace PromptDashboard.Api.Services.Security;\npublic class UserSessionValidator { }",
    "Services/AppUrls.cs": "namespace PromptDashboard.Api.Services;\npublic static class AppUrls { }",
    "Services/FooWorker.cs": "namespace PromptDashboard.Api.Services;\npublic class FooWorker : BackgroundService { public FooWorker(IFooService f) { } }",
    "Data/FooOwnerSeeder.cs": "namespace PromptDashboard.Api.Data;\npublic static class FooOwnerSeeder { public static Task SeedAsync(PromptDbContext c, string owner) { c.Foos.Add(null); return Task.CompletedTask; } }",
    "Data/PromptDbContext.cs": """
        namespace PromptDashboard.Api.Data;
        public class PromptDbContext : DbContext
        {
            public DbSet<User> Users { get; set; }
            public DbSet<Foo> Foos { get; set; }
            public DbSet<Team> Teams { get; set; }
        }
    """,
    "Models/User.cs": "namespace PromptDashboard.Api.Models;\npublic class User { public string Id { get; set; } }",
    "Models/AuthModels.cs": "namespace PromptDashboard.Api.Models;\npublic class LoginResponse { }",
    "Models/EmailLoginRequest.cs": "namespace PromptDashboard.Api.Models;\npublic class EmailLoginRequest { }",
    "Models/Foo.cs": "namespace PromptDashboard.Api.Models;\npublic class Foo { public int Id { get; set; } public string Team { get; set; } }",
    "Models/Team.cs": "namespace PromptDashboard.Api.Models;\npublic class Team { public int Id { get; set; } }",
    "Services/Helper.cs": "namespace PromptDashboard.Api.Services;\npublic static class Helper { public static int One() => 1; }",
    "Other/Helper.cs": "namespace PromptDashboard.Api.Other;\npublic static class Helper { public static int Two() => 2; }",
    "Services/FooService.cs": """
        using PromptDashboard.Api.Models;
        namespace PromptDashboard.Api.Services;
        public interface IFooService { Foo Get(); }
        public class FooService : IFooService
        {
            private readonly PromptDbContext _db;
            public Foo Get() { var t = _db.Foos.First(); var n = t.Team; var s = \"\"\"Team\"\"\"; return t; }
            public int H() => Helper.One();
        }
    """,
    "Services/FooReporter.cs": "namespace PromptDashboard.Api.Services;\npublic class FooReporter { public FooReporter(ReportSink s) {} public void R(IFooService f) {} }",
    "Services/ReportSink.cs": "namespace PromptDashboard.Api.Services;\npublic class ReportSink { }",
    "Services/BarService.cs": "namespace PromptDashboard.Api.Services;\npublic class BarService { public Team T; }",
    "Services/DatabaseSeeder.cs": "namespace PromptDashboard.Api.Services;\npublic static class DatabaseSeeder { public static Task SeedAdminUserAsync(PromptDbContext c) { c.Users.Add(null); return Task.CompletedTask; } }",
    "Data/FooSeeder.cs": "namespace PromptDashboard.Api.Data;\npublic static class FooSeeder { public static Task SeedAsync(PromptDbContext c) { c.Foos.Add(null); return Task.CompletedTask; } }",
    "Middleware/ApiKeyAuthMiddleware.cs": "namespace PromptDashboard.Api.Middleware;\npublic class ApiKeyAuthMiddleware { public ApiKeyAuthMiddleware(ApiKeyStore s) {} }",
    "Services/ApiKeyStore.cs": "namespace PromptDashboard.Api.Services;\npublic class ApiKeyStore { }",
    "Controllers/FooController.cs": """
        using PromptDashboard.Api.Services;
        namespace PromptDashboard.Api.Controllers;
        [ApiController]
        [Route("api/foo")]
        public class FooController : ControllerBase
        {
            public FooController(IFooService svc) {}
            [HttpGet("{id}")] public IActionResult Get(int id) => Ok();
            [HttpPost("{id}/run")] public IActionResult Run(int id) => Ok();
        }
    """,
}


@pytest.fixture
def ix(tmp_path, monkeypatch):
    api = tmp_path / "backend" / "PromptDashboard.Api"
    for rel, text in FIXTURE.items():
        p = api / rel
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(textwrap.dedent(text), encoding="utf-8")
    monkeypatch.setattr(extract, "PARENT_API", api)
    return extract.BackendIndex()


APP = {"slug": "foo", "namespace": "Foo.Api", "controllers": ["Foo"], "db": "foo.db", "jwt": "Foo",
       "fePort": 1, "bePort": 2, "pages": []}


def test_closure_follows_types_not_member_names(ix):
    files, entities, _ = extract.backend_closure(ix, dict(APP))
    assert "Services/FooService.cs" in files and "Models/Foo.cs" in files
    # `t.Team` (member) and "Team" (raw string) must not pull the Team entity in.
    assert "Models/Team.cs" not in files and "Team" not in entities
    # Helper resolved through the using, not both definitions.
    assert "Services/Helper.cs" in files and "Other/Helper.cs" not in files
    assert "Foo" in entities


def test_startup_keeps_only_the_apps_registrations(ix):
    files, _, _ = extract.backend_closure(ix, dict(APP))
    assert "Services/FooWorker.cs" in files               # hosted service consuming something the app has
    first = extract.gen_startup(ix, "Foo.Api", APP, files, extract.Report())
    # Names a held type and one the app lacks: reported so the caller pulls it in, never half-copied.
    assert first["missing"] == {"ReportSink"}
    rep = extract.Report()
    res = extract.gen_startup(ix, "Foo.Api", APP, files | {"Services/ReportSink.cs"}, rep)
    assert not res["missing"] and not rep.warnings
    text = res["files"]["Startup/Features.cs"]
    assert "AddScoped<IFooService, FooService>" in text and "ReportSink" in text and "// Foo things." in text
    assert "BarService" not in text and "if (fast)" not in text and "unusedOnceBarIsGone" not in text
    assert "AddOtherModule" not in text and "doesn't have" not in text      # method and its doc comment
    assert res["calls"] == ["    .AddAppSecurity(builder.Configuration, builder.Environment)", "    .AddFeatures()"]
    assert "Startup/Database.cs" not in res["files"]                        # the app picks its own database
    assert res["hosted"] == ["FooWorker"] and res["policies"] == {"general", "session"}
    sec = res["files"]["Startup/Security.cs"]
    assert '?? "Foo"' in sec and '"http://localhost:1", "http://localhost:2", publicOrigin' in sec and "5173" not in sec


def test_startup_refuses_to_lose_the_security_wiring(ix):
    files, _, _ = extract.backend_closure(ix, dict(APP))
    ix.startup["Startup/Security.cs"] = ix.startup["Startup/Security.cs"].replace("AddGuardedOutboundHttp", "AddPlainHttp")
    with pytest.raises(extract.GenError, match="AddGuardedOutboundHttp"):
        extract.gen_startup(ix, "Foo.Api", APP, files | {"Services/ReportSink.cs"}, extract.Report())


def test_seeders_come_from_the_database_initializer(ix):
    files, entities, _ = extract.backend_closure(ix, dict(APP))
    rep = extract.Report()
    cfg = {"denySeeders": ["DatabaseSeeder"], "seederArgs": {"curator.Id": "seedUserId"}}
    res = extract.gen_seeders(ix, "Foo.Api", APP, files, entities, cfg, rep)
    assert res["seeders"] == ["    await Foo.Api.Data.FooSeeder.SeedAsync(context);",
                              "    await Foo.Api.Data.FooOwnerSeeder.SeedAsync(context, seedUserId);"]
    assert {"Data/FooSeeder.cs", "Data/FooOwnerSeeder.cs"} <= res["files"] and not rep.warnings
    del cfg["seederArgs"]
    rep = extract.Report()
    assert len(extract.gen_seeders(ix, "Foo.Api", APP, files, entities, cfg, rep)["seeders"]) == 1
    assert any("curator.Id" in w for w in rep.warnings)


def test_pipeline_follows_the_parents_order(ix):
    files, _, _ = extract.backend_closure(ix, dict(APP))
    rep = extract.Report()
    lines = extract.gen_pipeline(ix, "Foo.Api", APP, files, {}, rep)["lines"]
    joined = "\n".join(lines)
    assert lines[0] == extract.DB_STEP
    assert joined.index("UseBaselineSecurityHeaders") < joined.index("UseStaticFiles") < joined.index("UseAuthentication")
    assert "Foo.Api.Middleware.FrontendGuardMiddleware" in joined and "MapFallbackToFile" in joined
    assert "UseHttpsRedirection" not in joined and "ApiKeyAuthMiddleware" not in joined
    # Dropped or unknown steps are never silent.
    assert any("ApiKeyAuthMiddleware" in w for w in rep.warnings) and any("UseSomethingNew" in w for w in rep.warnings)


def test_pipeline_without_a_required_step_is_an_error(ix):
    files, _, _ = extract.backend_closure(ix, dict(APP))
    ix.src["Program.cs"] = ix.src["Program.cs"].replace("app.UseBaselineSecurityHeaders(app.Environment);", "")
    with pytest.raises(extract.GenError, match="security headers"):
        extract.gen_pipeline(ix, "Foo.Api", APP, files, {}, extract.Report())


def test_split_statements():
    src = """
        // lead
        services.AddA(o => { o.X = 1; });
        static string F(int a) { return "}"; }
        if (x) services.AddB();
        if (y) { A(); } else { B(); }
        var z = new Z { P = 1 };
    """
    st, _tail = startup_gen.split(src)
    assert [s.text.split("(")[0].split(" =")[0] for s in st] == ["services.AddA", "static string F", "if ", "if ", "var z"]
    assert st[0].lead.strip() == "// lead" and st[2].body[0].text == "services.AddB();"
    assert not st[3].is_block and st[3].text.endswith("B(); }")            # if/else is never split


# ─────────────────────────────── schema ────────────────────────────────

SCHEMA = '''
internal static class SchemaStatements
{
    private static readonly SchemaStep[] SqliteOnly =
    {
        // Old mistake, only for the parent.
        new ConditionalStep("heal Plants", "SELECT 1", "DROP TABLE IF EXISTS Plants"),
        Table("Notes", "CREATE TABLE IF NOT EXISTS Notes (Id INTEGER, Body TEXT DEFAULT \'{}\')"),
        Index("IX_Notes", "CREATE INDEX IF NOT EXISTS IX_Notes ON Notes (Id, Body)"),
    };
    private static readonly SchemaStep[] PostgresOnly =
    {
        Table("Notes", @"CREATE TABLE IF NOT EXISTS ""Notes"" (""Id"" SERIAL)"),
    };
    private static readonly SchemaStep[] Shared =
    {
        Table("Plants", @"CREATE TABLE IF NOT EXISTS ""Plants"" (""Id"" {PK}, ""Name"" TEXT)"),
        Index("IX_Plants", @"CREATE INDEX IF NOT EXISTS ""IX_Plants"" ON ""Plants"" (""Name"")"),
        new AddColumnStep("Plants", "Light", "TEXT"),
        Table("Bills", @"CREATE TABLE IF NOT EXISTS ""Bills"" (""Id"" {PK})"),
    };
    private static readonly (string Table, string Column, string Sqlite, string? Postgres)[] AddedColumns =
    {
        ("Notes", "Pinned", "INTEGER NOT NULL DEFAULT 0", null),
        ("Bills", "Paid", "INTEGER", null),
    };
}
'''


def test_schema_keeps_the_apps_tables_and_never_drops():
    out, tables, healed = startup_gen.filter_schema(SCHEMA, lambda t: t in {"Plants", "Notes"}, {"Notes"}, postgres=False)
    assert tables == ["Plants"] and healed == ["heal Plants"]
    assert "DROP TABLE" not in out and "Bills" not in out and "SERIAL" not in out
    assert 'new AddColumnStep("Plants", "Light"' in out
    # EF owns Notes in this app: only its index stays.
    assert 'Table("Notes"' not in out and '"Pinned"' not in out and 'Index("IX_Notes"' in out


def test_schema_step_nobody_knows_is_an_error():
    with pytest.raises(startup_gen.StartupError, match="not recognised"):
        startup_gen.filter_schema(SCHEMA.replace("new ConditionalStep", "Surprise"), lambda t: True, set(), False)


def test_names_table_reads_sql_not_prose():
    def used(cs):
        return startup_gen.names_table(cs_scan.strip_comments(cs), "Plants")
    assert used('db.SqlQuery<X>($@"SELECT 1 FROM ""Plants"" WHERE 1");')
    assert used('cmd = "UPDATE Plants SET x = 1";')
    assert used('Count("Plants")')
    assert not used('// reads FROM Plants\nvar s = "Your Plants are fine";')
    assert not used('var x = "SELECT 1 FROM PlantsArchive";')


def test_strip_comments_keeps_strings():
    out = cs_scan.strip_comments('var a = "http://x"; // gone\n/* gone */ var b = @"/* kept */";')
    assert "http://x" in out and "/* kept */" in out and "gone" not in out


# ───────────────────────────── contract ────────────────────────────────

CONTROLLER = '''
[ApiController]
[Route("api/[controller]")]
public class PlantsController : ControllerBase
{
    [HttpGet] public IActionResult List() => Ok();
    [HttpGet("{id:int}")] public IActionResult Get(int id) => Ok();
    public class Nested { }
    [HttpPost("{id}/diagnose")] public IActionResult Diagnose(int id) => Ok();
    [HttpGet("/api/plant-care/{*path}")] public IActionResult Care(string path) => Ok();
}
'''


def test_split_controllers_sharing_a_prefix():
    base = '[Route("api/Prompts")]\npublic class {} : PromptControllerBase\n{{\n    [HttpPost("{}")] public IActionResult A() => Ok();\n}}\n'

    class Ix:
        src = {"Controllers/RunsController.cs": base.format("RunsController", "test"),
               "Controllers/ImportController.cs": base.format("ImportController", "import")}
    ctrls = list(Ix.src)
    assert extract.parent_route_map(Ix) == {"prompts": ctrls}
    assert extract.controllers_for(Ix, "prompts", ctrls, [["prompts", "test"]]) == ctrls[:1]
    assert extract.controllers_for(Ix, "prompts", ctrls, [["other"]]) == ctrls


def test_controller_templates_full_routes():
    t = contract.controller_templates(CONTROLLER, "Plants")
    assert t == ["api/plant-care/{*path}", "api/plants", "api/plants/{id:int}", "api/plants/{id}/diagnose"]


def test_frontend_calls_and_matching():
    src = """
      api.get('/plants')
      api.post(`/plants/${id}/diagnose`, body)
      api.get('/plants/' + id)
      fetch(`${API_BASE}/plants/${id}/water`)
      api.get(`/plant-care/a/b`)
      api.get('/plants?sort=' + s)
      apiFetch(`/plants/${id}/photo`)
      openAuthedEventSource('/notifications/stream', {})
    """
    calls = contract.frontend_calls(src)
    assert ["plants"] in calls
    assert ["plants", contract.HOLE, "diagnose"] in calls
    assert ["plants", contract.TAIL] in calls
    templates = contract.controller_templates(CONTROLLER, "Plants")
    assert contract.unserved(calls, templates) == ["/notifications/stream", "/plants/{}/photo", "/plants/{}/water"]


# ─────────────────────────────── csproj ────────────────────────────────

CSPROJ = """<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <UserSecretsId>abc</UserSecretsId>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="AWSSDK.BedrockRuntime" Version="3.7.400" />
    <PackageReference Include="AWSSDK.Core" Version="3.7.400" />
    <PackageReference Include="Azure.AI.OpenAI" Version="2.2.0-beta.4" />
    <PackageReference Include="OpenAI" Version="2.2.0-beta.4" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="8.0.0" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="8.0.0">
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
    <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="8.0.0" />
    <PackageReference Include="PdfSharp" Version="6.1.1" />
    <PackageReference Include="Some.New.Package" Version="1.0.0" />
  </ItemGroup>
</Project>
"""


def test_csproj_retarget_and_prune():
    s = csproj_prune.retarget(CSPROJ)
    assert "<TargetFramework>net10.0</TargetFramework>" in s and "UserSecretsId" not in s
    assert 'Include="Microsoft.EntityFrameworkCore.Sqlite" Version="10.0.16"' in s
    code = cs_scan.strip_code('using Azure.AI.OpenAI;\nvar c = new AzureOpenAIClient(); // PdfSharp\n'
                              'var s = "Npgsql";')
    out, removed, unknown = csproj_prune.prune(s, code)
    assert set(removed) == {"AWSSDK.BedrockRuntime", "AWSSDK.Core", "Npgsql.EntityFrameworkCore.PostgreSQL", "PdfSharp"}
    assert 'Include="OpenAI"' in out                     # companion of Azure.AI.OpenAI
    assert 'Include="Microsoft.EntityFrameworkCore.Design"' in out
    assert unknown == ["Some.New.Package"] and 'Include="Some.New.Package"' in out
    assert 'Include="Microsoft.OpenApi"' in out           # security pin added


# ───────────────────────────── transactional ───────────────────────────

def test_swap_in_carries_user_state(tmp_path):
    target, staging = tmp_path / "app", tmp_path / ".gen-app"
    (target / "backend" / "Old.Api" / "Data").mkdir(parents=True)
    (target / "backend" / "Old.Api" / "Data" / "Stale.cs").write_text("old source")
    (target / "backend" / "Old.Api" / "appsettings.json").write_text("{\"k\": 1}")
    (target / "backend" / "Old.Api" / "appsettings.example.json").write_text("{}")
    (target / "backend" / "Old.Api" / "app.db").write_text("db")
    (target / "frontend" / "node_modules" / "x").mkdir(parents=True)
    (target / "frontend" / "package-lock.json").write_text("{}")
    (staging / "backend" / "New.Api" / "Data").mkdir(parents=True)
    (staging / "backend" / "New.Api" / "Data" / "Fresh.cs").write_text("new source")
    (staging / "backend" / "New.Api" / "appsettings.example.json").write_text("{\"new\": true}")
    carried = extract.swap_in(staging, target, "New.Api")
    be = target / "backend" / "New.Api"
    assert (be / "appsettings.json").read_text() == "{\"k\": 1}"
    assert (be / "app.db").is_file()
    assert (be / "appsettings.example.json").read_text() == "{\"new\": true}"   # regenerated, not carried
    assert (be / "Data" / "Fresh.cs").is_file() and not (be / "Data" / "Stale.cs").exists()
    assert (target / "frontend" / "node_modules" / "x").is_dir()
    assert (target / "frontend" / "package-lock.json").is_file()
    assert not staging.exists()
    assert len(carried) == 4


def _old_and_new_app(tmp_path):
    target, staging = tmp_path / "app", tmp_path / ".gen-app"
    be = target / "backend" / "App.Api"
    be.mkdir(parents=True)
    (be / "app.db").write_text("precious")
    (be / "appsettings.json").write_text("mine")
    (be / "Old.cs").write_text("old source")
    (staging / "backend" / "App.Api").mkdir(parents=True)
    (staging / "backend" / "App.Api" / "New.cs").write_text("new source")
    return target, staging


@pytest.mark.parametrize("cwd_locked", [False, True])
def test_swap_in_failure_puts_the_old_app_back(tmp_path, monkeypatch, cwd_locked):
    """The rename of the new app into place fails for good: databases, settings
    and source must all be where they were (they used to be deleted with staging)."""
    target, staging = _old_and_new_app(tmp_path)
    before = {p.relative_to(target).as_posix(): p.read_text() for p in target.rglob("*") if p.is_file()}
    real = os.rename

    def rename(src, dst):
        src, dst = Path(src), Path(dst)
        if src == staging or (cwd_locked and src.parent == staging):
            raise PermissionError(5, "Access is denied")
        if cwd_locked and src == target:
            raise PermissionError(32, "in use")
        return real(src, dst)
    monkeypatch.setattr(extract.os, "rename", rename)
    monkeypatch.setattr(extract.time, "sleep", lambda s: None)
    with pytest.raises(extract.SwapError) as e:
        extract.swap_in(staging, target, "App.Api")
    assert e.value.restored
    assert {p.relative_to(target).as_posix(): p.read_text() for p in target.rglob("*") if p.is_file()} == before
    assert not list(tmp_path.glob(".old-*"))


def test_swap_in_survives_a_transient_lock_and_a_locked_folder(tmp_path, monkeypatch):
    target, staging = _old_and_new_app(tmp_path)
    real, fails = os.rename, {"n": 3}

    def rename(src, dst):
        if Path(src) == target:
            raise PermissionError(32, "in use")          # some process's cwd: refill in place
        if fails["n"]:
            fails["n"] -= 1
            raise PermissionError(5, "Access is denied")
        return real(src, dst)
    monkeypatch.setattr(extract.os, "rename", rename)
    monkeypatch.setattr(extract.time, "sleep", lambda s: None)
    extract.swap_in(staging, target, "App.Api")
    be = target / "backend" / "App.Api"
    assert (be / "app.db").read_text() == "precious" and (be / "appsettings.json").read_text() == "mine"
    assert (be / "New.cs").is_file() and not (be / "Old.cs").exists()
    assert sorted(p.name for p in tmp_path.iterdir()) == ["app"]


def test_outdated_packages(tmp_path):
    (tmp_path / "package.json").write_text('{"dependencies": {"a": "^2.1.0", "b": "^1.0.0", "c": "~5.9.3", "d": "^0.4.0"}}')
    assert extract.outdated_packages(tmp_path) == []           # nothing installed: a plain first install
    for name, v in {"a": "2.4.0", "c": "5.10.0", "d": "0.5.1"}.items():
        (tmp_path / "node_modules" / name).mkdir(parents=True)
        (tmp_path / "node_modules" / name / "package.json").write_text('{"version": "%s"}' % v)
    assert extract.outdated_packages(tmp_path) == ["b", "c", "d"]


# ───────────────────────────── load_jsonc ──────────────────────────────

def test_load_jsonc_accepts_comments_and_trailing_commas():
    text = '{\n  // comment\n  "Url": "http://x//y", /* block */\n  "List": [1, 2,],\n  "Esc": "a\\"//b",\n}'
    assert extract.load_jsonc(text) == {"Url": "http://x//y", "List": [1, 2], "Esc": 'a"//b'}


# ───────────────────────────── local_mode ──────────────────────────────

def test_local_mode_frontend_ports(tmp_path):
    import local_mode
    fe = tmp_path / "frontend"
    fe.mkdir()
    (fe / "vite.config.ts").write_text("export default { server: { port: 5280, strictPort: true } }", encoding="utf-8")
    assert local_mode.frontend_ports(tmp_path) == [5280]


# ───────────────────────────── css purge ───────────────────────────────

def test_css_purge_drops_only_what_another_page_owns():
    css = """@import url("x.css");
:root { --a: 1px; }
/* card */
.card, .admin-table td:not(.card) { color: red; }
.admin-table { color: blue }
.status-paid { color: green }
.x-chip { color: green }
.third-party .admin-table { color: red }
.third-party { color: pink }
.card:is(.admin-table, .y) { color: teal }
a:hover::after { content: "}.admin-table{"; }
@media (max-width: 1px) { .admin-table { color: red } .card { color: red } }
@media print { .admin-table { color: red } }
@keyframes spin { from { opacity: 0 } to { opacity: 1 } }
"""
    parent = css_purge.words(["card admin-table status-paid x-chip"])
    unused = css_purge.Unused(["<div className={`card status-${s} ${k}-chip`}/>"], parent)
    out = css_purge.purge(css, unused)
    assert out.count("admin-table") == 2                      # inside :is(...) and inside a string
    assert ".card { color: red; }" in out.replace(".card  {", ".card {")
    for kept in ("--a", ".status-paid", ".x-chip", ".third-party { color: pink }", "@keyframes spin", '@import url("x.css");'):
        assert kept in out
    assert "@media print" not in out and out.count("@media") == 1
    assert out.count("{") - out.count("}") == css.count("{") - css.count("}")


# ───────────────────────────── overlays ────────────────────────────────

def _overlay(tmp_path, monkeypatch):
    base, edited = tmp_path / "base", tmp_path / "edited"
    for d, app_tsx in ((base, "a\nb\nc\nd\ne\n"), (edited, "a\nb\nHAND\nd\ne\n")):
        (d / "frontend" / "src").mkdir(parents=True)
        (d / "frontend" / "src" / "App.tsx").write_text(app_tsx, encoding="utf-8")
    (edited / "frontend" / "src" / "Mine.tsx").write_text("mine\n", encoding="utf-8")
    monkeypatch.setattr(overlays, "OVERLAYS", tmp_path / "overlays")
    assert overlays.make("foo", base, edited) == (1, 1)
    return base


def test_overlay_survives_a_moved_context(tmp_path, monkeypatch):
    app = _overlay(tmp_path, monkeypatch)
    f = app / "frontend" / "src" / "App.tsx"
    f.write_text("new top\n" + f.read_text(encoding="utf-8"), encoding="utf-8")
    assert overlays.apply(app, "foo") == ["frontend/src/App.tsx", "frontend/src/Mine.tsx"]
    assert f.read_text(encoding="utf-8") == "new top\na\nb\nHAND\nd\ne\n"
    assert (app / "frontend" / "src" / "Mine.tsx").read_text(encoding="utf-8") == "mine\n"
    assert overlays.apply(app, "no-overlay") == []


def test_overlay_that_no_longer_fits_is_an_error(tmp_path, monkeypatch):
    app = _overlay(tmp_path, monkeypatch)
    (app / "frontend" / "src" / "App.tsx").write_text("rewritten\n", encoding="utf-8")
    with pytest.raises(overlays.OverlayError, match="App.tsx"):
        overlays.apply(app, "foo")


def test_hand_written_files_block_regeneration(tmp_path):
    target, staging = _old_and_new_app(tmp_path)
    (target / "backend" / "App.Api" / "MyFeature.cs").write_text("class Mine {}")
    assert extract.foreign_files(target, staging, {"Old.cs"}) == ["backend/App.Api/MyFeature.cs"]


# ─────────────────────────── security check ────────────────────────────

BAD = {
    "a.cs": 'var t = ctx.Request.Query["access_token"].ToString();',
    "b.cs": "var p = await _context.Prompts.FindAsync(id);\nif (p == null) return NotFound();\n_context.Prompts.Remove(p);",
    "c.cs": "options.KnownProxies.Clear();",
    "d.cs": 'args.Add("--no-sandbox");',
    "e.tsx": "const md = (s: string) =>\n  s.replace(/`(.+?)`/g, '<b>$1</b>')\nx = <p dangerouslySetInnerHTML={{ __html: md(t) }} />",
    "f.ts": "const u = `/x?access_token=${t}`",
    "g.md": "see https://www.gen-prompt.me/x",
    "h.cs": 'var password = "Sup3rSecret!";',
    "i.json": '{"ApiKey": "abcd1234efgh5678"}',
}
GOOD = {
    "a.cs": '// Query["access_token"] is refused\nvar t = ctx.Request.Query["ticket"].ToString();',
    "b.cs": "var p = await _context.Prompts.FindAsync(id);\nif (p.UserId != userId) return Forbid();\n_context.Prompts.Remove(p);",
    "d.cs": 'if (RunningAsRoot()) args.Insert(0, "--no-sandbox");',
    "e.tsx": "function hl(s: string) {\n  return escapeHtml(s).replace(/a/g, '<b>a</b>')\n}\nconst h = hl(t)\n"
             "x = <p dangerouslySetInnerHTML={{ __html: h }} />; y = v.replace(/_/g, ' ')",
    "h.cs": 'var key = config["Jwt:Key"]; var password = "";',
    "i.json": '{"ApiKey": "", "Password": "<your password 1>"}',
}


@pytest.mark.parametrize("name", sorted(BAD))
def test_security_check_finds(name):
    assert security_check.scan_text(name, BAD[name]), name


@pytest.mark.parametrize("name", sorted(GOOD))
def test_security_check_accepts(name):
    assert security_check.scan_text(name, GOOD[name]) == []


def test_security_check_exit_code(tmp_path, capsys):
    (tmp_path / "foo").mkdir()
    f = tmp_path / "foo" / "a.cs"
    f.write_text(GOOD["a.cs"], encoding="utf-8")
    assert security_check.main(["--root", str(tmp_path), "foo"]) == 0
    f.write_text(BAD["a.cs"], encoding="utf-8")
    assert security_check.main(["--root", str(tmp_path), "foo"]) == 1
    assert security_check.main(["--root", str(tmp_path), "not-there"]) == 1


# ─────────────────────────────── smoke ─────────────────────────────────

def test_smoke_notices_lost_data():
    before = {"A": ({"Id", "X"}, 3), "B": ({"Id"}, 1), "C": ({"Id"}, 1)}
    after = {"A": ({"Id"}, 2), "C": ({"Id", "New"}, 1)}
    assert smoke.lost(before, after) == ["A: columns gone: ['X']", "A: 3 rows before, 2 after", "table B is gone"]
    assert smoke.lost(before, before) == []


def test_smoke_get_paths():
    ops = {"/api/a": {"get": {}}, "/api/a/{id}": {"get": {}}, "/api/b": {"post": {}}, "/api/n/stream": {"get": {}},
           "/api/q": {"get": {"parameters": [{"required": True}]}}}
    assert smoke.get_paths({"paths": ops}) == ["/api/a"]


# ───────────────────────── against the real parent ─────────────────────

def test_real_apps_generate_clean(tmp_path):
    """A small app, the two with overlays, and the biggest one, from the parent in
    this repo: no errors, and none of the known flaws. Catches parent drift
    without needing .NET or Node."""
    slugs = ["plant-doctor", "cosmos", "interaction-intelligence", "prompt-studio"]
    manifest = extract.json.loads(extract.read(extract.MANIFEST))
    apps = {a["slug"]: a for a in manifest["apps"]}
    ix = extract.BackendIndex()
    for slug in slugs:
        r = extract.build_app(ix, apps[slug], tmp_path, manifest["startup"], known=set())
        assert r["errors"] == [], slug
        assert [w for w in r["warnings"] if "allowed by manifest" not in w] == [], slug
        assert security_check.scan_app(tmp_path / slug) == []
    assert (tmp_path / "cosmos/backend/Cosmos.Api/Services/KnowledgeFolderScanner.cs").is_file()
    assert "/recordings" in (tmp_path / "interaction-intelligence/frontend/src/App.tsx").read_text(encoding="utf-8")
