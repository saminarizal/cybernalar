using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Scopes;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Siklus hidup proyek (permintaan pengguna 2026-12-29): proyek terarsip dapat diaktifkan kembali (unarchive),
/// asesmen tetap dapat dihapus walau proyek diarsipkan, dan seluruh proyek dapat dihapus permanen lewat transaksi
/// purge dengan jejak audit yang tetap ada. Memakai rekaman Bandit nyata yang sama dengan uji lain.
/// </summary>
public sealed class ProjectLifecycleTests : IAsyncLifetime
{
    private readonly ReplayEngine _engine = new();
    private TestWorkspace _ws = null!;
    private Project _project = null!;
    private string _ruleId = null!;
    private string _repoId = null!;

    public async ValueTask InitializeAsync()
    {
        _ws = await TestWorkspace.CreateAsync(configure: s =>
        {
            s.AddSingleton<IEngineHost>(_engine);
            s.AddSingleton<IEngineClient>(_engine);
        });
        _project = await _ws.CreateProjectAsync("Portal Akademik", AssessmentType.Sast);
        var auth = (await _ws.Get<IAuthorizationRepository>().ListByProjectAsync(_project.Id)).Single();
        _repoId = (await _ws.Get<IAssetRepository>().ListByProjectAsync(_project.Id)).Single().Id;
        _ruleId = (await _ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(_project.Id, auth.Id, null, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null))).Id;
    }

    public async ValueTask DisposeAsync() => await _ws.DisposeAsync();

    private Task<Assessment> NewAssessmentAsync(string name) =>
        _ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(_project.Id, name, AssessmentDomain.Sast, null, false, [_ruleId]));

    private async Task<List<FindingListItem>> ImportBanditAsync(Assessment assessment)
    {
        await _ws.Get<ImportService>().ImportAsync(new ImportCommand(assessment.Id, _repoId, _engine.Register("bandit.result.json", "bandit.json", Path.Combine(_ws.DataRoot, "reports"))));
        return (await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, AssessmentId = assessment.Id, Limit = 100 })).Items.ToList();
    }

    [Fact]
    public async Task Archived_project_can_be_reactivated_and_accepts_new_work()
    {
        var service = _ws.Get<ProjectService>();
        await service.ArchiveAsync(_project.Id);
        Assert.True((await service.RequireAsync(_project.Id)).IsArchived);
        // Saat terarsip, asesmen baru ditolak.
        await Assert.ThrowsAsync<DomainRuleException>(() => NewAssessmentAsync("Ditolak saat arsip"));

        await service.UnarchiveAsync(_project.Id);

        var reactivated = await service.RequireAsync(_project.Id);
        Assert.False(reactivated.IsArchived);
        Assert.Null(reactivated.ArchivedAt);
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'project.reactivated'"));
        // Setelah aktif kembali, pekerjaan baru diterima lagi.
        var assessment = await NewAssessmentAsync("SAST setelah aktif");
        Assert.NotNull(await _ws.Get<IAssessmentRepository>().GetAsync(assessment.Id));
    }

    [Fact]
    public async Task Reactivating_an_active_project_is_rejected()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<ProjectService>().UnarchiveAsync(_project.Id));
    }

    [Fact]
    public async Task Assessment_can_be_deleted_while_project_is_archived()
    {
        var assessment = await NewAssessmentAsync("SAST untuk dibersihkan");
        var findings = await ImportBanditAsync(assessment);
        Assert.NotEmpty(findings);
        await _ws.Get<ProjectService>().ArchiveAsync(_project.Id);

        // Arsip tidak lagi menghalangi penghapusan asesmen.
        var preview = await _ws.Get<AssessmentService>().PreviewDeletionAsync(assessment.Id);
        Assert.True(preview.CanDelete, string.Join(" ", preview.Blockers));
        Assert.DoesNotContain(preview.Blockers, b => b.Contains("archived", StringComparison.OrdinalIgnoreCase));

        await _ws.Get<AssessmentService>().DeleteAsync(assessment.Id);

        Assert.Null(await _ws.Get<IAssessmentRepository>().GetAsync(assessment.Id));
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM findings"));
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT allow_purge FROM purge_guard"));
    }

    [Fact]
    public async Task Whole_project_is_purged_with_files_removed_and_audit_kept()
    {
        var assessment = await NewAssessmentAsync("SAST proyek penuh");
        var findings = await ImportBanditAsync(assessment);
        Assert.NotEmpty(findings);
        var shas = (await _ws.Get<ImportService>().HistoryAsync(_project.Id, assessment.Id)).Select(s => s.Sha256).ToList();
        var files = shas.Select(h => Path.Combine(_ws.WorkspaceRoot, "files", "imports", h)).ToList();
        Assert.All(files, f => Assert.True(File.Exists(f), f));
        // Berfungsi walau proyek diarsipkan.
        await _ws.Get<ProjectService>().ArchiveAsync(_project.Id);

        var preview = await _ws.Get<ProjectService>().PreviewDeletionAsync(_project.Id);
        Assert.Equal(1, preview.AssessmentCount);
        Assert.Equal(findings.Count, preview.FindingCount);
        Assert.Equal(1, preview.SourceCount);

        var result = await _ws.Get<ProjectService>().DeleteAsync(_project.Id);

        Assert.Equal(shas.Count, result.UnreferencedFiles.Count);
        Assert.All(files, f => Assert.False(File.Exists(f), f));
        Assert.Null(await _ws.Get<IProjectRepository>().GetAsync(_project.Id));
        foreach (var table in new[] { "projects", "assessments", "findings", "raw_results", "assessment_sources", "assets", "authorizations", "scan_runs" })
        {
            Assert.Equal(0, await TestSeed.ScalarAsync(_ws, $"SELECT count(*) FROM {table}"));
        }
        // Jejak audit (termasuk project.deleted) tetap ada setelah purge.
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'project.deleted'"));
        Assert.True(await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs") > 0);
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT allow_purge FROM purge_guard"));
    }
}
