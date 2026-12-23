using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Scopes;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Integrasi pipeline impor (ADR-0019): SQLite sungguhan, penyimpanan berkas sungguhan, dan keluaran engine
/// NYATA yang direkam (Bandit 1.9.4, Semgrep 1.190.0, Trivy, OSV-Scanner 2.8.0, ZAP 2.17.1 terhadap
/// tests/sample-apps/vuln-python). Angka yang diuji adalah jumlah sebenarnya di rekaman tersebut.
/// </summary>
public sealed class ImportPipelineTests : IAsyncLifetime
{
    private readonly ReplayEngine _engine = new();
    private TestWorkspace _ws = null!;
    private Project _project = null!;
    private string _authorizationId = null!;
    private Asset _repo = null!;
    private string Reports => Path.Combine(_ws.DataRoot, "reports");

    public async ValueTask InitializeAsync()
    {
        _ws = await TestWorkspace.CreateAsync(configure: s =>
        {
            s.AddSingleton<IEngineHost>(_engine);
            s.AddSingleton<IEngineClient>(_engine);
        });
        _project = await _ws.CreateProjectAsync("Inventaris", AssessmentType.Sast, AssessmentType.Sca, AssessmentType.Dast, AssessmentType.Configuration);
        _authorizationId = (await _ws.Get<IAuthorizationRepository>().ListByProjectAsync(_project.Id)).Single().Id;
        _repo = (await _ws.Get<IAssetRepository>().ListByProjectAsync(_project.Id)).Single();
    }

    public async ValueTask DisposeAsync() => await _ws.DisposeAsync();

    private async Task<Assessment> AssessmentAsync(string name, AssessmentDomain domain, params (ScopeRuleType Type, ScopePatternKind Kind, string Pattern, string? AssetId)[] rules)
    {
        var ids = new List<string>();
        foreach (var (type, kind, pattern, assetId) in rules)
        {
            ids.Add((await _ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(_project.Id, _authorizationId, assetId, type, kind, pattern, null))).Id);
        }
        return await _ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(_project.Id, name, domain, null, false, ids));
    }

    private Task<ImportOutcome> ImportAsync(Assessment assessment, Asset asset, string recorded) =>
        _ws.Get<ImportService>().ImportAsync(new ImportCommand(assessment.Id, asset.Id, _engine.Register(recorded, recorded.Replace(".result", "", StringComparison.Ordinal), Reports)));

    [Fact]
    public async Task Two_sast_tools_are_deduplicated_into_shared_findings()
    {
        var sast = await AssessmentAsync("SAST rilis 1", AssessmentDomain.Sast, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));

        var bandit = await ImportAsync(sast, _repo, "bandit.result.json");
        Assert.Equal(("bandit-json", "L3", 12, 12, 0, 12, 0), (bandit.DetectedFormat, bandit.SupportLevel, bandit.RawCount, bandit.InScopeCount, bandit.QuarantinedCount, bandit.NewFindingCount, bandit.MergedFindingCount));

        var semgrep = await ImportAsync(sast, _repo, "semgrep.result.json");
        // SQL injection (CWE-89, baris 15) dan command injection (CWE-78, baris 21) dilaporkan kedua alat.
        Assert.Equal((5, 3, 2), (semgrep.RawCount, semgrep.NewFindingCount, semgrep.MergedFindingCount));

        var queries = _ws.Get<IFindingQueries>();
        var page = await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 });
        Assert.Equal(15, page.Total);
        var sqli = page.Items.Single(i => i.PrimaryLocation == "src/inventory.py:15" && i.Cwe.Contains("CWE-89", StringComparison.Ordinal));
        Assert.Equal(2, sqli.SourceCount);
        Assert.Contains("Bandit", sqli.Tools, StringComparison.Ordinal);
        Assert.Contains("Semgrep", sqli.Tools, StringComparison.Ordinal);
        Assert.Equal(Severity.High, sqli.Severity); // Bandit MEDIUM + Semgrep ERROR -> tertinggi
        Assert.Equal(ValidationStatus.NotValidated, sqli.Validation);

        var raws = await queries.RawResultsAsync(sqli.Id);
        Assert.Equal(["primary", "location_cwe"], raws.Select(r => r.CorrelationRule).ToArray());
        Assert.All(raws, r => Assert.Equal("in_scope", r.ScopeDecision));

        var history = await queries.HistoryAsync(sqli.Id);
        Assert.Contains(history, h => h.Kind == FindingHistoryKind.Detected);
        Assert.Contains(history, h => h.Kind == FindingHistoryKind.Correlated);

        var sources = await _ws.Get<ImportService>().HistoryAsync(_project.Id, sast.Id);
        Assert.Equal(2, sources.Count);
        Assert.All(sources, s => Assert.Equal("completed", s.Status));
        Assert.True((await _ws.Get<IDatabaseMaintenance>().VerifyAuditChainAsync()).IsIntact);
    }

    [Fact]
    public async Task Results_outside_authorized_scope_are_quarantined_or_excluded()
    {
        var sast = await AssessmentAsync("SAST sebagian", AssessmentDomain.Sast,
            (ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null),
            (ScopeRuleType.Exclude, ScopePatternKind.PathGlob, "src/reports.py", null));
        var outcome = await ImportAsync(sast, _repo, "bandit.result.json");
        // reports.py memuat 4 hasil Bandit (B307 eval, B306 mktemp, B311 random, B103 chmod).
        Assert.Equal((12, 8, 4, 8), (outcome.RawCount, outcome.InScopeCount, outcome.QuarantinedCount, outcome.NewFindingCount));
        await using var c = await _ws.OpenRawAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT scope_decision, count(*) FROM raw_results GROUP BY scope_decision ORDER BY 1";
        var rows = new List<(string, long)>();
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                rows.Add((r.GetString(0), r.GetInt64(1)));
            }
        }
        Assert.Equal([("excluded", 4L), ("in_scope", 8L)], rows);
    }

    [Fact]
    public async Task Import_requires_scope_rules_and_active_authorization()
    {
        var noRules = await AssessmentAsync("Tanpa cakupan", AssessmentDomain.Sast);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => ImportAsync(noRules, _repo, "bandit.result.json"));
        Assert.Contains("scope rule", ex.Message, StringComparison.Ordinal);

        var authorization = (await _ws.Get<IAuthorizationRepository>().ListByProjectAsync(_project.Id)).Single();
        var withRules = await AssessmentAsync("Dengan cakupan", AssessmentDomain.Sast, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "**", null));
        authorization.Revoke(DateTimeOffset.UtcNow);
        await _ws.Get<IAuthorizationRepository>().RevokeAsync(authorization);
        var revoked = await Assert.ThrowsAsync<DomainRuleException>(() => ImportAsync(withRules, _repo, "bandit.result.json"));
        Assert.Contains("authorization", revoked.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_same_report_cannot_be_imported_twice_into_one_assessment()
    {
        var sast = await AssessmentAsync("SAST ganda", AssessmentDomain.Sast, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        var path = _engine.Register("bandit.result.json", "bandit.json", Reports);
        await _ws.Get<ImportService>().ImportAsync(new ImportCommand(sast.Id, _repo.Id, path));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<ImportService>().ImportAsync(new ImportCommand(sast.Id, _repo.Id, path)));
        Assert.Contains("already imported", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unsupported_report_is_recorded_as_failed_and_can_be_retried()
    {
        var sast = await AssessmentAsync("SAST gagal", AssessmentDomain.Sast, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        var unknown = Path.Combine(Reports, "catatan.json");
        Directory.CreateDirectory(Reports);
        await File.WriteAllTextAsync(unknown, "{\"hello\":\"world\"}");
        var ex = await Assert.ThrowsAsync<ImportFailedException>(() => _ws.Get<ImportService>().ImportAsync(new ImportCommand(sast.Id, _repo.Id, unknown)));
        Assert.Equal("unsupported_format", ex.Code);
        var history = await _ws.Get<ImportService>().HistoryAsync(_project.Id, sast.Id);
        Assert.Equal(("failed", "L0"), (history.Single().Status, history.Single().SupportLevel));
        // Impor gagal tidak menghalangi impor ulang berkas yang sama (indeks unik parsial).
        await Assert.ThrowsAsync<ImportFailedException>(() => _ws.Get<ImportService>().ImportAsync(new ImportCommand(sast.Id, _repo.Id, unknown)));
        Assert.Equal(2, (await _ws.Get<ImportService>().HistoryAsync(_project.Id, sast.Id)).Count);
    }

    [Fact]
    public async Task Cancellation_is_tracked_in_assessment_history()
    {
        var sast = await AssessmentAsync("SAST batal", AssessmentDomain.Sast, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        _engine.PollsUntilDone = int.MaxValue;
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));
        var path = _engine.Register("bandit.result.json", "bandit.json", Reports);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _ws.Get<ImportService>().ImportAsync(new ImportCommand(sast.Id, _repo.Id, path), null, cts.Token));
        var source = (await _ws.Get<ImportService>().HistoryAsync(_project.Id, sast.Id)).Single();
        Assert.Equal("cancelled", source.Status);
        Assert.Single(_engine.Cancelled);
    }

    [Fact]
    public async Task Two_sca_tools_merge_by_package_and_vulnerability_id()
    {
        var sca = await AssessmentAsync("SCA dependensi", AssessmentDomain.Sca, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "requirements.txt", null));
        var trivy = await ImportAsync(sca, _repo, "trivy.result.json");
        // 75 kerentanan di requirements.txt; 22 hasil misconfig di deploy/ berada di luar cakupan.
        Assert.Equal((97, 75, 22, 75), (trivy.RawCount, trivy.InScopeCount, trivy.QuarantinedCount, trivy.NewFindingCount));
        var osv = await ImportAsync(sca, _repo, "osv.result.json");
        Assert.Equal((133, 0, 75), (osv.RawCount, osv.NewFindingCount, osv.MergedFindingCount));

        var page = await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Text = "CVE-2019-14234" });
        var finding = Assert.Single(page.Items);
        Assert.Equal(FindingType.Dependency, finding.Type);
        Assert.Equal(Severity.Critical, finding.Severity);
        var detail = await _ws.Get<IFindingQueries>().GetAsync(finding.Id);
        Assert.Contains("CVE-2019-14234", detail!.VulnIds);
        Assert.Contains(detail.VulnIds, v => v.StartsWith("PYSEC-", StringComparison.Ordinal));
        var raws = await _ws.Get<IFindingQueries>().RawResultsAsync(finding.Id);
        Assert.Equal(3, raws.Count); // Trivy + OSV (PYSEC dan GHSA)
        Assert.Contains(raws, r => r.CorrelationRule == "package_vuln");
    }

    [Fact]
    public async Task Dast_findings_group_instances_and_mask_cookie_values()
    {
        var web = await _ws.Get<AssetService>().RegisterAsync(new RegisterAssetCommand(_project.Id, AssetType.WebApplication, "inventaris-uji", "http://127.0.0.1:8765/", null, null));
        var dast = await AssessmentAsync("DAST pasif", AssessmentDomain.Dast, (ScopeRuleType.Include, ScopePatternKind.UrlPrefix, "http://127.0.0.1:8765/", web.Id));
        var outcome = await ImportAsync(dast, web, "zap.result.json");
        Assert.Equal((40, 40, 11), (outcome.RawCount, outcome.InScopeCount, outcome.NewFindingCount));
        var page = await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Types = [FindingType.Web], Limit = 50 });
        Assert.Equal(11, page.Total);
        Assert.All(page.Items, i => Assert.Equal("inventaris-uji", i.AssetName));
        var cookie = page.Items.Single(i => i.Title == "Cookie No HttpOnly Flag");
        var raws = await _ws.Get<IFindingQueries>().RawResultsAsync(cookie.Id);
        Assert.Equal(4, raws.Count);
        Assert.DoesNotContain(raws, r => (r.Snippet ?? "").Contains("demo123", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Validation_requires_justification_evidence_and_keeps_scanner_results_distinct()
    {
        var sast = await AssessmentAsync("SAST validasi", AssessmentDomain.Sast, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        await ImportAsync(sast, _repo, "bandit.result.json");
        await ImportAsync(sast, _repo, "semgrep.result.json");
        var queries = _ws.Get<IFindingQueries>();
        var validation = _ws.Get<ValidationService>();
        var all = (await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 })).Items;
        var sqli = all.Single(i => i.PrimaryLocation == "src/inventory.py:15" && i.Cwe.Contains("CWE-89", StringComparison.Ordinal));
        var evidence = await _ws.Get<IEvidenceRepository>().ListAsync(new EvidenceQuery { FindingId = sqli.Id });
        Assert.Equal(2, evidence.Count); // satu bukti impor per hasil mentah

        await Assert.ThrowsAsync<DomainRuleException>(() => validation.DecideAsync(new ValidationCommand(sqli.Id, ValidationStatus.Confirmed, "SQLi nyata", [evidence[0].Id])));
        await Assert.ThrowsAsync<DomainRuleException>(() => validation.DecideAsync(new ValidationCommand(sqli.Id, ValidationStatus.Confirmed, "Kueri dibangun dengan pemformatan string tanpa parameter", [])));
        await validation.DecideAsync(new ValidationCommand(sqli.Id, ValidationStatus.UnderReview, "Ditinjau", []));
        var confirmed = await validation.DecideAsync(new ValidationCommand(sqli.Id, ValidationStatus.Confirmed, "Kueri dibangun dengan pemformatan string tanpa parameter", [evidence[0].Id]));
        Assert.Equal((ValidationStatus.Confirmed, 1), (confirmed.Status, confirmed.EvidenceCount));

        // Temuan Bandit B608 dan Semgrep sudah tergabung; temuan kedua yang mirip ditandai duplikat dengan temuan utama.
        var md5 = all.Single(i => i.Cwe.Contains("CWE-328", StringComparison.Ordinal) && i.Tools == "Semgrep");
        var banditMd5 = all.Single(i => i.Cwe.Contains("CWE-327", StringComparison.Ordinal) || (i.Title.Contains("md5", StringComparison.OrdinalIgnoreCase) && i.Id != md5.Id));
        await Assert.ThrowsAsync<DomainRuleException>(() => validation.DecideAsync(new ValidationCommand(md5.Id, ValidationStatus.Duplicate, "Hash MD5 yang sama dilaporkan Bandit", [], md5.Id)));
        await validation.DecideAsync(new ValidationCommand(md5.Id, ValidationStatus.Duplicate, "Hash MD5 yang sama dilaporkan Bandit", [], banditMd5.Id));
        var dup = (await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Validation = ValidationStatus.Duplicate })).Items.Single();
        Assert.Equal(banditMd5.DisplayKey, dup.DuplicateOfKey);

        var scanner = await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Origin = FindingOrigin.ScannerReported, Limit = 100 });
        var human = await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Origin = FindingOrigin.HumanValidated, Limit = 100 });
        Assert.Equal((13, 2), (scanner.Total, human.Total));
        Assert.All(human.Items, i => Assert.True(i.IsHumanValidated));
        Assert.All(scanner.Items, i => Assert.False(i.IsHumanValidated));

        var decisions = await queries.DecisionsAsync(sqli.Id);
        Assert.Equal([ValidationStatus.Confirmed, ValidationStatus.UnderReview], decisions.Select(d => d.Status).ToArray());
        var history = await queries.HistoryAsync(sqli.Id);
        Assert.Equal(2, history.Count(h => h.Kind == FindingHistoryKind.Validation));
        Assert.True((await _ws.Get<IDatabaseMaintenance>().VerifyAuditChainAsync()).IsIntact);
    }

    [Fact]
    public async Task Filtering_sorting_grouping_and_search()
    {
        var sast = await AssessmentAsync("SAST kueri", AssessmentDomain.Sast, (ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        await ImportAsync(sast, _repo, "bandit.result.json");
        await ImportAsync(sast, _repo, "semgrep.result.json");
        var queries = _ws.Get<IFindingQueries>();

        var byTool = await queries.GroupAsync(new FindingQuery { ProjectId = _project.Id, Grouping = FindingGrouping.Tool });
        Assert.Equal(15, byTool.Sum(g => g.Count));
        var severity = await queries.GroupAsync(new FindingQuery { ProjectId = _project.Id, Grouping = FindingGrouping.Severity });
        Assert.Contains(severity, g => g.Label == "High");

        var semgrepOnly = await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Tool = "Semgrep", Limit = 50 });
        Assert.Equal(5, semgrepOnly.Total);
        var cwe89 = await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Cwe = 89 });
        Assert.Single(cwe89.Items);
        var search = await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Text = "CWE-78" });
        Assert.True(search.Total >= 2);

        var byTitle = await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Sort = FindingSort.TitleAsc, Limit = 100 });
        Assert.Equal(byTitle.Items.Select(i => i.Title).Order(StringComparer.OrdinalIgnoreCase).ToArray(), byTitle.Items.Select(i => i.Title).ToArray());
        var grouped = await queries.ListAsync(new FindingQuery { ProjectId = _project.Id, Grouping = FindingGrouping.Type, Limit = 100 });
        Assert.All(grouped.Items, i => Assert.Equal("code", i.GroupKey));

        var tools = await queries.ToolsAsync(_project.Id);
        Assert.Equal(["Bandit", "Semgrep"], tools.ToArray());
    }
}
