using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Remediation;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Remediation;
using CyberNalar.Domain.Scopes;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Hapus asesmen (permintaan pengguna 2026-12-28): transaksi purge, data turunan ikut terhapus, jejak audit tetap,
/// berkas impor yang tidak lagi dirujuk dihapus, dan penolakan bila data dipakai remediasi atau laporan beku.
/// Hasil impor memakai rekaman Bandit nyata yang sama dengan uji pelaporan.
/// </summary>
public sealed class AssessmentDeletionTests : IAsyncLifetime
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
    public async Task Draft_assessment_without_imports_is_deleted_and_audited()
    {
        var draft = await NewAssessmentAsync("Draft kosong");
        var service = _ws.Get<AssessmentService>();
        var preview = await service.PreviewDeletionAsync(draft.Id);
        Assert.True(preview.CanDelete);
        Assert.Equal((0, 0, 0), (preview.SourceCount, preview.FindingCount, preview.ScanRunCount));

        await service.DeleteAsync(draft.Id);

        Assert.Null(await _ws.Get<IAssessmentRepository>().GetAsync(draft.Id));
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'assessment.deleted'"));
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT allow_purge FROM purge_guard"));
    }

    [Fact]
    public async Task Imported_data_and_unreferenced_files_are_removed()
    {
        var assessment = await NewAssessmentAsync("SAST lama");
        var findings = await ImportBanditAsync(assessment);
        Assert.NotEmpty(findings);
        // Keputusan manusia dan riwayatnya ikut terhapus lewat purge (tabel ini menolak DELETE di luar purge).
        await _ws.Get<ValidationService>().DecideAsync(new ValidationCommand(findings[0].Id, ValidationStatus.FalsePositive, "Kode uji yang tidak dikirim ke produksi.", []));
        // Penyimpanan berbasis isi: files/imports/<sha256> (ContentStore).
        var shas = (await _ws.Get<ImportService>().HistoryAsync(_project.Id, assessment.Id)).Select(s => s.Sha256).ToList();
        var files = shas.Select(h => Path.Combine(_ws.WorkspaceRoot, "files", "imports", h)).ToList();
        Assert.All(files, f => Assert.True(File.Exists(f), f));

        var preview = await _ws.Get<AssessmentService>().PreviewDeletionAsync(assessment.Id);
        Assert.True(preview.CanDelete, string.Join(" ", preview.Blockers));
        Assert.Equal((1, findings.Count), (preview.SourceCount, preview.FindingCount));

        var result = await _ws.Get<AssessmentService>().DeleteAsync(assessment.Id);

        Assert.Equal(shas.Count, result.UnreferencedFiles.Count);
        Assert.All(files, f => Assert.False(File.Exists(f), f));
        foreach (var table in new[] { "findings", "raw_results", "assessment_sources", "validation_decisions" })
        {
            Assert.Equal(0, await TestSeed.ScalarAsync(_ws, $"SELECT count(*) FROM {table}"));
        }
        Assert.True(await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'validation.decided' OR action LIKE 'import.%'") > 0);
    }

    [Fact]
    public async Task Deletion_is_refused_when_findings_feed_remediation()
    {
        var assessment = await NewAssessmentAsync("SAST dengan remediasi");
        var findings = await ImportBanditAsync(assessment);
        var target = findings[0];
        await _ws.Get<EvidenceService>().AddNoteAsync(target.Id, $"Reproduksi {target.DisplayKey}: galat SQL pada id=1'.", false);
        var evidence = (await _ws.Get<IEvidenceRepository>().ListAsync(new EvidenceQuery { FindingId = target.Id })).Select(e => e.Id).ToList();
        await _ws.Get<ValidationService>().DecideAsync(new ValidationCommand(target.Id, ValidationStatus.Confirmed, "Direproduksi manual.", [evidence[0]]));
        await _ws.Get<RemediationService>().CreateAsync(new NewRemediationTask(_project.Id, "Perbaiki query login", null, "Tim Backend", RemediationPriority.High, null, [target.Id]));

        var preview = await _ws.Get<AssessmentService>().PreviewDeletionAsync(assessment.Id);
        Assert.False(preview.CanDelete);
        Assert.Contains(preview.Blockers, b => b.Contains("remediation", StringComparison.Ordinal));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<AssessmentService>().DeleteAsync(assessment.Id));
        Assert.Contains("cannot be deleted", ex.Message, StringComparison.Ordinal);
        Assert.NotNull(await _ws.Get<IAssessmentRepository>().GetAsync(assessment.Id));
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT allow_purge FROM purge_guard"));
    }
}
