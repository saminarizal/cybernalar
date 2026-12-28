using System.Security.Cryptography;
using System.Text.Json.Nodes;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Scans;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Scopes;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Pemindaian otomatis (ADR-0025): gerbang cakupan, izin jaringan per proyek, catatan scan_runs dan audit,
/// serta impor keluaran alat lewat jalur impor yang sama. Engine dipalsukan; hasil impor memakai rekaman
/// Trivy nyata yang sama dengan uji pipeline impor.
/// </summary>
public sealed class ScanServiceTests : IAsyncLifetime
{
    private readonly ReplayEngine _engine = new();
    private TestWorkspace _ws = null!;
    private Project _project = null!;
    private string _authorizationId = null!;
    private string _codeFolder = null!;

    public async ValueTask InitializeAsync()
    {
        _ws = await TestWorkspace.CreateAsync(configure: s =>
        {
            s.AddSingleton<IEngineHost>(_engine);
            s.AddSingleton<IEngineClient>(_engine);
        });
        _project = await _ws.CreateProjectAsync("Portal", AssessmentType.Sca, AssessmentType.Dast);
        _authorizationId = (await _ws.Get<IAuthorizationRepository>().ListByProjectAsync(_project.Id)).Single().Id;
        _codeFolder = Directory.CreateDirectory(Path.Combine(_ws.DataRoot, "src-portal")).FullName;
    }

    public async ValueTask DisposeAsync() => await _ws.DisposeAsync();

    private Task<Asset> AssetAsync(AssetType type, string locator) =>
        _ws.Get<AssetService>().RegisterAsync(new RegisterAssetCommand(_project.Id, type, $"aset-{Guid.NewGuid():N}"[..12], locator, null, null));

    private async Task<Assessment> AssessmentAsync(AssessmentDomain domain, params (ScopeRuleType Type, ScopePatternKind Kind, string Pattern)[] rules)
    {
        var ids = new List<string>();
        foreach (var (type, kind, pattern) in rules)
        {
            ids.Add((await _ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(_project.Id, _authorizationId, null, type, kind, pattern, null))).Id);
        }
        return await _ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(_project.Id, $"Asesmen {domain} {Guid.NewGuid():N}"[..30], domain, null, false, ids));
    }

    [Fact]
    public async Task Web_target_must_match_an_include_rule_and_not_an_exclusion()
    {
        var web = await AssetAsync(AssetType.WebApplication, "https://staging.portal.example.ac.id/");
        var service = _ws.Get<ScanService>();

        var ok = await AssessmentAsync(AssessmentDomain.Dast, (ScopeRuleType.Include, ScopePatternKind.Host, "portal.example.ac.id"));
        var plan = await service.PlanAsync(ok.Id, web.Id);
        Assert.Equal(["staging.portal.example.ac.id"], plan.AllowedHosts);
        Assert.Equal(["zap", "nuclei"], plan.Scanners.Select(s => s.Id));

        var other = await AssessmentAsync(AssessmentDomain.Dast, (ScopeRuleType.Include, ScopePatternKind.Host, "lain.example.ac.id"));
        await Assert.ThrowsAsync<DomainRuleException>(() => service.PlanAsync(other.Id, web.Id));

        var excluded = await AssessmentAsync(AssessmentDomain.Dast, (ScopeRuleType.Include, ScopePatternKind.Host, "example.ac.id"),
            (ScopeRuleType.Exclude, ScopePatternKind.Host, "staging.portal.example.ac.id"));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => service.PlanAsync(excluded.Id, web.Id));
        Assert.Contains("exclusion", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ftp://portal.example.ac.id/")]
    [InlineData("https://user:pw@portal.example.ac.id/")]
    [InlineData("portal.example.ac.id")]
    public void Web_target_url_is_validated(string locator) =>
        Assert.Throws<DomainRuleException>(() => ScanService.WebTargetHost(locator));

    [Fact]
    public async Task Web_scan_is_refused_until_project_network_permission_is_on()
    {
        var web = await AssetAsync(AssetType.WebApplication, "https://portal.example.ac.id/");
        var dast = await AssessmentAsync(AssessmentDomain.Dast, (ScopeRuleType.Include, ScopePatternKind.Host, "portal.example.ac.id"));
        var service = _ws.Get<ScanService>();

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => service.RunAsync(new ScanCommand(dast.Id, web.Id, ["zap"]), null, null, CancellationToken.None));
        Assert.Contains("Network access", ex.Message, StringComparison.Ordinal);
        Assert.Empty(_engine.JsonCalls);
    }

    [Fact]
    public async Task Settings_default_off_and_changes_are_audited()
    {
        var service = _ws.Get<ScanService>();
        Assert.Equal(ProjectScanSettings.Default(_project.Id), await service.GetSettingsAsync(_project.Id));
        await service.SaveSettingsAsync(new ProjectScanSettings(_project.Id, true, true, false, true));
        Assert.Equal(new ProjectScanSettings(_project.Id, true, true, false, true), await service.GetSettingsAsync(_project.Id));
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'scan.settings_changed'"));
    }

    [Fact]
    public async Task Install_requires_tool_download_permission()
    {
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<ScanService>().InstallAsync(_project.Id, ["trivy"], null, CancellationToken.None));
        Assert.Contains("tool downloads", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Code_scan_output_is_imported_and_recorded()
    {
        var repo = await AssetAsync(AssetType.SourceRepository, _codeFolder);
        var sca = await AssessmentAsync(AssessmentDomain.Sca, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "requirements.txt"));
        var service = _ws.Get<ScanService>();
        await service.SaveSettingsAsync(new ProjectScanSettings(_project.Id, false, true, false));
        _engine.JsonResponder = (method, path, body, _) =>
        {
            Assert.Equal("v1/jobs", path);
            Assert.Equal("1.4", body!["contract"]!.GetValue<string>());
            var jobId = body["job_id"]!.GetValue<string>();
            var payload = body["payload"]!;
            Assert.Equal(_codeFolder, payload["target"]!["path"]!.GetValue<string>());
            Assert.False(payload["network"]!["osv_api"]!.GetValue<bool>());
            var file = _engine.Register("trivy.result.json", "trivy.json", Path.Combine(_engine.WorkspaceRoot!, "scans", jobId));
            var output = new JsonObject
            {
                ["path"] = $"scans/{jobId}/trivy.json",
                ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))),
                ["size"] = new FileInfo(file).Length,
                ["expected_format"] = "trivy-json",
            };
            return new JsonObject
            {
                ["status"] = "succeeded",
                ["result"] = new JsonObject
                {
                    ["tool"] = new JsonObject { ["id"] = "trivy", ["name"] = "Trivy", ["version"] = "0.77.0", ["sha256"] = new string('a', 64) },
                    ["argv"] = new JsonArray("trivy", "fs"),
                    ["exit_code"] = 0,
                    ["duration_s"] = 12.5,
                    ["outputs"] = new JsonArray(output),
                    ["warnings"] = new JsonArray(),
                    ["stderr_tail"] = "",
                    ["network"] = new JsonObject { ["target_hosts"] = new JsonArray(), ["data_hosts"] = new JsonArray("mirror.gcr.io") },
                },
            };
        };

        var results = await service.RunAsync(new ScanCommand(sca.Id, repo.Id, ["trivy", "osv-scanner"]), null, null, CancellationToken.None);

        var trivy = results.Single(r => r.ToolId == "trivy");
        Assert.Equal("succeeded", trivy.Status);
        // Rekaman Trivy yang sama dengan uji pipeline: 75 hasil dalam cakupan requirements.txt.
        Assert.Equal((97, 75, 75), (trivy.Import!.RawCount, trivy.Import.InScopeCount, trivy.Import.NewFindingCount));
        Assert.Equal("skipped", results.Single(r => r.ToolId == "osv-scanner").Status);
        Assert.Single(_engine.JsonCalls);

        var runs = await service.HistoryAsync(sca.Id);
        var run = Assert.Single(runs);
        Assert.Equal(("trivy", "succeeded", "0.77.0", 0), (run.ToolId, run.Status, run.ToolVersion, run.ExitCode));
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'scan.started'"));
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM scan_runs WHERE source_id IS NOT NULL"));
    }

    [Fact]
    public async Task Engine_failure_is_recorded_without_import()
    {
        var repo = await AssetAsync(AssetType.SourceRepository, _codeFolder);
        var sca = await AssessmentAsync(AssessmentDomain.Sca, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "**"));
        _engine.JsonResponder = (_, _, _, _) => new JsonObject
        {
            ["status"] = "failed",
            ["error"] = new JsonObject { ["code"] = "hash_mismatch", ["title"] = "File hash does not match", ["status"] = 409, ["detail"] = "The downloaded file does not match the pinned SHA-256; it was deleted and not run." },
        };
        var results = await _ws.Get<ScanService>().RunAsync(new ScanCommand(sca.Id, repo.Id, ["trivy"]), null, null, CancellationToken.None);
        var trivy = Assert.Single(results);
        Assert.Equal("failed", trivy.Status);
        Assert.Contains("SHA-256", trivy.Message, StringComparison.Ordinal);
        Assert.Equal("failed", Assert.Single(await _ws.Get<ScanService>().HistoryAsync(sca.Id)).Status);
    }

    [Theory]
    [InlineData(AssessmentDomain.Sast, "opengrep,gitleaks")]
    [InlineData(AssessmentDomain.Sca, "trivy,osv-scanner")]
    [InlineData(AssessmentDomain.Configuration, "gitleaks,trivy")]
    [InlineData(AssessmentDomain.Mixed, "opengrep,gitleaks,trivy,osv-scanner")]
    public void Code_tools_follow_the_assessment_type(AssessmentDomain domain, string expected) =>
        Assert.Equal(expected, string.Join(',', ScannerCatalog.For(AssetType.SourceRepository, domain).Select(s => s.Id)));

    [Fact]
    public async Task Code_scan_needs_an_existing_folder()
    {
        var repo = await AssetAsync(AssetType.SourceRepository, "git.example.ac.id/biro-ti/portal");
        var sca = await AssessmentAsync(AssessmentDomain.Sca, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "**"));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<ScanService>().PlanAsync(sca.Id, repo.Id));
        Assert.Contains("existing folder", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resilience_test_is_refused_until_the_project_permission_is_on()
    {
        var web = await AssetAsync(AssetType.WebApplication, "https://staging.portal.example.ac.id/");
        var dast = await AssessmentAsync(AssessmentDomain.Dast, (ScopeRuleType.Include, ScopePatternKind.Host, "portal.example.ac.id"));
        var service = _ws.Get<ScanService>();

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            service.RunResilienceAsync(dast.Id, web.Id, new ResilienceOptions(), null, null, CancellationToken.None));
        Assert.Contains("resilience-testing permission", ex.Message, StringComparison.Ordinal);
        Assert.Empty(_engine.JsonCalls);
    }

    [Fact]
    public async Task Resilience_test_rejects_code_assets()
    {
        var repo = await AssetAsync(AssetType.SourceRepository, _codeFolder);
        var sca = await AssessmentAsync(AssessmentDomain.Sca, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "**"));
        await _ws.Get<ScanService>().SaveSettingsAsync(new ProjectScanSettings(_project.Id, false, false, false, true));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            _ws.Get<ScanService>().RunResilienceAsync(sca.Id, repo.Id, new ResilienceOptions(), null, null, CancellationToken.None));
        Assert.Contains("web application", ex.Message, StringComparison.Ordinal);
    }
}
