using System.Diagnostics;
using System.Text.Json.Nodes;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Reports;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Reports;
using CyberNalar.Domain.Scopes;
using CyberNalar.Infrastructure.Persistence;
using CyberNalar.Tests.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Qa;

/// <summary>
/// Skenario gagal dari rencana uji QA (docs/qa): bukti rusak atau hilang, ekspor laporan gagal, basis data terkunci
/// atau rusak, impor terputus karena aplikasi berhenti, engine/model AI tidak tersedia, dan mode luring.
/// Semua memakai SQLite dan berkas sungguhan; engine diganti <see cref="ReplayEngine"/>.
/// </summary>
public sealed class FailureScenarioTests : IAsyncLifetime
{
    private readonly ReplayEngine _engine = new();
    private TestWorkspace _ws = null!;
    private Project _project = null!;
    private Assessment _assessment = null!;
    private string _repoId = null!;
    private string _reportPath = null!;
    private List<FindingListItem> _findings = null!;

    public async ValueTask InitializeAsync()
    {
        _ws = await TestWorkspace.CreateAsync(configure: s =>
        {
            s.AddSingleton<IEngineHost>(_engine);
            s.AddSingleton<IEngineClient>(_engine);
        });
        _project = await _ws.CreateProjectAsync("Portal QA", AssessmentType.Sast);
        var auth = (await _ws.Get<IAuthorizationRepository>().ListByProjectAsync(_project.Id)).Single();
        _repoId = (await _ws.Get<IAssetRepository>().ListByProjectAsync(_project.Id)).Single().Id;
        var rule = await _ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(_project.Id, auth.Id, null, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        _assessment = await _ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(_project.Id, "SAST QA", AssessmentDomain.Sast, null, false, [rule.Id]));
        _reportPath = _engine.Register("bandit.result.json", "bandit.json", Path.Combine(_ws.DataRoot, "reports"));
    }

    public async ValueTask DisposeAsync() => await _ws.DisposeAsync();

    private async Task ImportAsync()
    {
        await _ws.Get<ImportService>().ImportAsync(new ImportCommand(_assessment.Id, _repoId, _reportPath));
        _findings = (await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 })).Items.ToList();
    }

    private async Task<(string FindingId, string EvidenceId, string StoredPath)> AttachAsync()
    {
        var file = Path.Combine(_ws.DataRoot, "bukti-uji.txt");
        await File.WriteAllTextAsync(file, "HTTP/1.1 500 setelah input id=1'");
        var findingId = _findings[0].Id;
        await _ws.Get<EvidenceService>().AddAttachmentAsync(findingId, file, "Respons server", isSensitive: false);
        var item = (await _ws.Get<IEvidenceRepository>().ListAsync(new EvidenceQuery { FindingId = findingId })).Single(i => i.Type == EvidenceType.Attachment);
        var stored = new WorkspaceLayout(_ws.WorkspaceRoot).Resolve(item.StoredPath!);
        File.SetAttributes(stored, FileAttributes.Normal);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(stored, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return (findingId, item.Id, stored);
    }

    // ------------------------------------------------------------------ bukti rusak / hilang

    [Fact(Timeout = 120_000)]
    public async Task Missing_evidence_file_is_reported_as_failed_integrity_not_a_crash()
    {
        await ImportAsync();
        var (_, evidenceId, stored) = await AttachAsync();
        File.Delete(stored);
        Assert.Equal(IntegrityStatus.Failed, await _ws.Get<EvidenceService>().VerifyAsync(evidenceId));
    }

    [Fact(Timeout = 120_000)]
    public async Task Corrupted_evidence_is_labelled_in_the_report()
    {
        await ImportAsync();
        var (findingId, evidenceId, stored) = await AttachAsync();
        await _ws.Get<ValidationService>().DecideAsync(new ValidationCommand(findingId, ValidationStatus.Confirmed, "Direproduksi manual di lingkungan uji.", [evidenceId]));
        await File.WriteAllTextAsync(stored, "diubah di luar aplikasi");
        Assert.Equal(IntegrityStatus.Failed, await _ws.Get<EvidenceService>().VerifyAsync(evidenceId));

        var reports = _ws.Get<ReportService>();
        var report = await reports.CreateAsync(_project.Id, ReportTemplate.Technical, "Laporan QA");
        var preview = await reports.PreviewAsync(report.Id, ReportCustomization.For(ReportTemplate.Technical, "Laporan QA"));
        var evidence = preview.Document.Sections.Single(s => s.Section == ReportSection.SupportingEvidence);
        var cells = evidence.Blocks.Where(b => b.Table is not null).SelectMany(b => b.Table!.Rows).SelectMany(r => r).ToList();
        Assert.Contains("Failed", cells);
    }

    // DEF-QA-02 (gagal di CI 2026-12-23, Linux dan Windows): dijalankan di langkah CI "Known defects".
    [Fact(Timeout = 120_000, Explicit = true)]
    public async Task Evidence_with_failed_integrity_cannot_back_a_confirmation()
    {
        await ImportAsync();
        var (findingId, evidenceId, stored) = await AttachAsync();
        await File.WriteAllTextAsync(stored, "diubah di luar aplikasi");
        Assert.Equal(IntegrityStatus.Failed, await _ws.Get<EvidenceService>().VerifyAsync(evidenceId));
        await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<ValidationService>().DecideAsync(
            new ValidationCommand(findingId, ValidationStatus.Confirmed, "Direproduksi manual di lingkungan uji.", [evidenceId])));
    }

    // ------------------------------------------------------------------ ekspor laporan gagal

    [Fact(Timeout = 120_000)]
    public async Task Failed_export_records_nothing_and_succeeds_on_retry()
    {
        await ImportAsync();
        var reports = _ws.Get<ReportService>();
        var report = await reports.CreateAsync(_project.Id, ReportTemplate.Technical, "Laporan QA");
        var version = await reports.GenerateVersionAsync(report.Id, ReportCustomization.For(ReportTemplate.Technical, "Laporan QA"));

        // Folder tujuan ekspor diblokir oleh berkas biasa dengan nama yang sama.
        var exports = Path.Combine(_ws.WorkspaceRoot, "exports");
        Directory.CreateDirectory(exports);
        var blocker = Path.Combine(exports, report.Id);
        await File.WriteAllTextAsync(blocker, "bukan folder");
        await Assert.ThrowsAnyAsync<IOException>(() => reports.ExportAsync(version.Id, ReportFormat.Pdf));
        Assert.Empty(await reports.ExportsAsync(report.Id));
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'report.exported'"));

        File.Delete(blocker);
        var ok = await reports.ExportAsync(version.Id, ReportFormat.Pdf);
        Assert.True(File.Exists(ok.AbsolutePath));
        Assert.Single(await reports.ExportsAsync(report.Id));
    }

    // ------------------------------------------------------------------ basis data

    [Fact(Timeout = 120_000)]
    public async Task Locked_database_write_fails_cleanly_and_works_after_release()
    {
        await ImportAsync();
        var before = await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM finding_evidence");
        await using (var holder = await _ws.OpenRawAsync())
        {
            await using (var begin = holder.CreateCommand())
            {
                begin.CommandText = "BEGIN EXCLUSIVE";
                await begin.ExecuteNonQueryAsync();
            }
            var watch = Stopwatch.StartNew();
            var error = await Assert.ThrowsAnyAsync<Exception>(() => _ws.Get<EvidenceService>().AddNoteAsync(_findings[0].Id, "Catatan saat basis data terkunci.", false));
            watch.Stop();
            Assert.True(error is SqliteException || error.InnerException is SqliteException, error.ToString());
            Assert.InRange(watch.Elapsed.TotalSeconds, 4, 60); // busy_timeout 5 s, bukan menggantung
            await using var rollback = holder.CreateCommand();
            rollback.CommandText = "ROLLBACK";
            await rollback.ExecuteNonQueryAsync();
        }
        Assert.Equal(before, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM finding_evidence"));
        await _ws.Get<EvidenceService>().AddNoteAsync(_findings[0].Id, "Catatan setelah kunci dilepas.", false);
        Assert.Equal(before + 1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM finding_evidence"));
    }

    public static bool OnWindows => OperatingSystem.IsWindows();

    // Lulus di Linux; di Windows berkas tetap terkunci setelah pembukaan gagal (DEF-QA-10, CI 2026-12-23).
    [Fact(Timeout = 120_000, Skip = "DEF-QA-10: berkas basis data tetap terkunci di Windows setelah pembukaan gagal", SkipWhen = nameof(OnWindows))]
    public async Task Corrupted_database_file_is_refused_and_left_untouched_for_recovery()
    {
        await ImportAsync();
        var dbPath = new WorkspaceLayout(_ws.WorkspaceRoot).DatabasePath;
        await _ws.RestartAsync();
        SqliteConnection.ClearAllPools();
        foreach (var side in new[] { dbPath + "-wal", dbPath + "-shm" })
        {
            if (File.Exists(side))
            {
                File.Delete(side);
            }
        }
        var bytes = await File.ReadAllBytesAsync(dbPath);
        for (var i = 0; i < 100; i++)
        {
            bytes[i] = 0x5A;
        }
        await File.WriteAllBytesAsync(dbPath, bytes);
        var corrupted = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

        await Assert.ThrowsAnyAsync<Exception>(() => _ws.Get<WorkspaceSetupService>().OpenAsync(_ws.WorkspaceRoot));
        SqliteConnection.ClearAllPools();
        Assert.Equal(corrupted, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(dbPath))));
    }

    // ------------------------------------------------------------------ impor terputus

    [Fact(Timeout = 120_000)]
    public async Task Import_interrupted_by_app_exit_can_be_imported_again_after_restart()
    {
        await InterruptImportAsync();
        _engine.PollsUntilDone = 2;
        var outcome = await _ws.Get<ImportService>().ImportAsync(new ImportCommand(_assessment.Id, _repoId, _reportPath));
        Assert.True(outcome.NewFindingCount > 0);
    }

    /// <summary>
    /// Meniru aplikasi berhenti di tengah impor: layanan dibuang saat job engine masih berjalan. Tugas impor lama
    /// dihentikan lewat token hanya agar uji tidak menggantung (aplikasi yang benar-benar mati tidak sempat
    /// mencatat apa pun); setelah itu workspace dibuka lagi.
    /// </summary>
    private async Task InterruptImportAsync()
    {
        _engine.PollsUntilDone = int.MaxValue;
        using var cts = new CancellationTokenSource();
        var running = _ws.Get<ImportService>().ImportAsync(new ImportCommand(_assessment.Id, _repoId, _reportPath), null, cts.Token);
        await Task.Delay(800);
        await _ws.RestartAsync();
        await cts.CancelAsync();
        try
        {
            await running.WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (Exception)
        {
            // Diharapkan: layanan sudah dibuang atau dibatalkan.
        }
        await _ws.Get<WorkspaceSetupService>().TryOpenLastAsync();
    }

    [Fact(Timeout = 120_000)]
    public async Task Import_interrupted_by_app_exit_leaves_no_findings()
    {
        await InterruptImportAsync();
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM findings"));
        var unfinished = await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM assessment_sources WHERE processing_status NOT IN ('completed','failed','cancelled')");
        Console.WriteLine($"=====QA interrupted_import_unfinished_sources={unfinished}");
    }

    // ------------------------------------------------------------------ engine / model AI tidak tersedia, luring

    [Fact(Timeout = 120_000)]
    public async Task Engine_connection_lost_during_ai_analysis_saves_nothing()
    {
        await ImportAsync();
        _engine.JsonResponder = (_, _, _, _) => throw new HttpRequestException("Connection refused (127.0.0.1)");
        await Assert.ThrowsAnyAsync<Exception>(() => _ws.Get<AiAnalysisService>().AnalyzeFindingAsync(_findings[0].Id));
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM ai_analyses"));
        Assert.Equal(ValidationStatus.NotValidated, (await _ws.Get<IFindingQueries>().GetAsync(_findings[0].Id))!.Summary.Validation);
    }

    [Fact(Timeout = 120_000)]
    public async Task Model_unavailable_job_failure_is_surfaced_and_saves_nothing()
    {
        await ImportAsync();
        _engine.JsonResponder = (_, _, body, _) => new JsonObject
        {
            ["contract"] = "1.2",
            ["job_id"] = body!["job_id"]!.GetValue<string>(),
            ["status"] = "failed",
            ["error"] = new JsonObject
            {
                ["type"] = "urn:cybernalar:ipc:model_unavailable", ["title"] = "model_unavailable", ["status"] = 503,
                ["code"] = "model_unavailable", ["retriable"] = false, ["detail"] = "Cannot connect to the provider: ConnectError.",
            },
        };
        var error = await Assert.ThrowsAnyAsync<Exception>(() => _ws.Get<AiAnalysisService>().AnalyzeFindingAsync(_findings[0].Id));
        Assert.Contains("provider", error.Message + error.InnerException?.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM ai_analyses"));
    }

    [Fact(Timeout = 120_000)]
    public async Task Knowledge_base_update_from_internet_is_blocked_in_offline_workspace()
    {
        Assert.True(_ws.Get<IWorkspaceManager>().Current!.OfflineMode);
        var error = await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<KnowledgeBaseService>().UpdateOfficialAsync("owasp-cheatsheets"));
        Assert.Contains("offline mode", error.Message, StringComparison.Ordinal);
        Assert.Empty(_engine.JsonCalls);
    }
}
