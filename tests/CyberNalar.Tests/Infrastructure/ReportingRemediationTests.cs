using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Remediation;
using CyberNalar.Application.Reports;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Remediation;
using CyberNalar.Domain.Reports;
using CyberNalar.Domain.Scopes;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Remediasi dan laporan dengan SQLite sungguhan dan data hasil impor Bandit (engine direkam). Berkas ekspor dibuka
/// kembali dengan pembaca independen (PdfPig, OpenXml, System.Text.Json) untuk memeriksa isinya.
/// </summary>
public sealed class ReportingRemediationTests : IAsyncLifetime
{
    private readonly ReplayEngine _engine = new();
    private TestWorkspace _ws = null!;
    private Project _project = null!;
    private List<FindingListItem> _findings = null!;

    public async ValueTask InitializeAsync()
    {
        _ws = await TestWorkspace.CreateAsync(configure: s =>
        {
            s.AddSingleton<IEngineHost>(_engine);
            s.AddSingleton<IEngineClient>(_engine);
        });
        _project = await _ws.CreateProjectAsync("Portal Akademik", AssessmentType.Sast);
        var auth = (await _ws.Get<IAuthorizationRepository>().ListByProjectAsync(_project.Id)).Single();
        var repo = (await _ws.Get<IAssetRepository>().ListByProjectAsync(_project.Id)).Single();
        var rule = await _ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(_project.Id, auth.Id, null, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        var assessment = await _ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(_project.Id, "SAST", AssessmentDomain.Sast, null, false, [rule.Id]));
        await _ws.Get<ImportService>().ImportAsync(new ImportCommand(assessment.Id, repo.Id, _engine.Register("bandit.result.json", "bandit.json", Path.Combine(_ws.DataRoot, "reports"))));
        _findings = (await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 })).Items.ToList();
    }

    public async ValueTask DisposeAsync() => await _ws.DisposeAsync();

    private async Task<string> ConfirmAsync(FindingListItem finding, string reason = "Direproduksi manual; input tidak diparameterisasi.")
    {
        await _ws.Get<EvidenceService>().AddNoteAsync(finding.Id, $"Reproduksi {finding.DisplayKey}: request dengan id=1' menghasilkan galat SQL.", false);
        var evidence = await EvidenceOf(finding.Id);
        await _ws.Get<ValidationService>().DecideAsync(new ValidationCommand(finding.Id, ValidationStatus.Confirmed, reason, [evidence[0]]));
        return evidence[0];
    }

    private async Task<List<string>> EvidenceOf(string findingId) =>
        (await _ws.Get<IEvidenceRepository>().ListAsync(new EvidenceQuery { FindingId = findingId })).Select(e => e.Id).ToList();

    private ValidationStatus StatusOf(string findingId) =>
        _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 }).Result.Items.Single(i => i.Id == findingId).Validation;

    [Fact]
    public async Task Remediation_requires_validated_findings_evidence_and_human_approval_to_resolve()
    {
        var service = _ws.Get<RemediationService>();
        var unvalidated = _findings[0];
        await Assert.ThrowsAsync<DomainRuleException>(() => service.CreateAsync(new NewRemediationTask(_project.Id, "Perbaiki query", null, "Tim Backend", RemediationPriority.High, null, [unvalidated.Id])));

        var target = _findings[1];
        await ConfirmAsync(target);
        var task = await service.CreateAsync(new NewRemediationTask(_project.Id, "Ganti query dengan prepared statement", "Gunakan parameter.", "Tim Backend",
            RemediationPriority.Critical, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)), [target.Id]));
        Assert.Equal(RemediationStatus.Open, task.Task.Status);
        Assert.Single(task.History);

        await Assert.ThrowsAsync<DomainRuleException>(() => service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.Resolved, "Sudah diperbaiki")));
        await service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.InProgress, "Mulai dikerjakan"));
        await Assert.ThrowsAsync<DomainRuleException>(() => service.AddNoteAsync(task.Task.Id, "Done", 100));
        var noted = await service.AddNoteAsync(task.Task.Id, "Query di modul user sudah diganti.", 80);
        Assert.Equal(80, noted.Task.ProgressPercent);
        await service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.PendingVerification, "Siap diuji ulang"));

        // Tanpa bukti per temuan: ditolak oleh aturan Domain sebelum menyentuh basis data.
        await Assert.ThrowsAsync<DomainRuleException>(() => service.VerifyAsync(new RemediationVerificationCommand(task.Task.Id, VerificationOutcome.Approved,
            "Diuji ulang dengan sqlmap; tidak rentan lagi.", new Dictionary<string, IReadOnlyCollection<string>>())));
        // Penolakan mengembalikan item ke Dikerjakan.
        var rejected = await service.VerifyAsync(new RemediationVerificationCommand(task.Task.Id, VerificationOutcome.Rejected,
            "Bukti belum menunjukkan perbaikan di cabang rilis.", new Dictionary<string, IReadOnlyCollection<string>>()));
        Assert.Equal(RemediationStatus.InProgress, rejected.Task.Status);
        await service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.PendingVerification, "Perbaikan dipindah ke rilis"));

        await _ws.Get<EvidenceService>().AddNoteAsync(target.Id, "Uji ulang setelah perbaikan: sqlmap tidak menemukan injeksi.", false);
        var retest = (await EvidenceOf(target.Id)).Last();
        // DEF-QA-11: "Fix verified" langsung dari tinjauan validasi ditolak selama item remediasi masih terbuka.
        await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<ValidationService>().DecideAsync(
            new ValidationCommand(target.Id, ValidationStatus.FixedVerified, "Diverifikasi langsung dari tinjauan validasi.", [retest.Id])));
        var done = await service.VerifyAsync(new RemediationVerificationCommand(task.Task.Id, VerificationOutcome.Approved,
            "Diuji ulang dengan sqlmap pada rilis 1.4; tidak rentan lagi.", new Dictionary<string, IReadOnlyCollection<string>> { [target.Id] = [retest] }));
        Assert.Equal((RemediationStatus.Resolved, 100), (done.Task.Status, done.Task.ProgressPercent));
        Assert.NotNull(done.Task.ClosedAt);
        var verification = done.Verifications.Last();
        Assert.Equal(VerificationOutcome.Approved, verification.Outcome);
        Assert.Equal(retest, Assert.Single(verification.Evidence).EvidenceId);
        Assert.Equal(ValidationStatus.FixedVerified, StatusOf(target.Id));

        // Dibuka kembali: temuan kembali terkonfirmasi dengan bukti konfirmasi sebelumnya; progres direset.
        await Assert.ThrowsAsync<DomainRuleException>(() => service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.Reopened, "regresi")));
        var reopened = await service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.Reopened, "Regresi ditemukan pada pemindaian berikutnya."));
        Assert.Equal((RemediationStatus.Reopened, 0, null), (reopened.Task.Status, reopened.Task.ProgressPercent, reopened.Task.ResolvedVerificationId));
        Assert.Equal(ValidationStatus.Confirmed, StatusOf(target.Id));
        Assert.Equal([RemediationStatus.Open, RemediationStatus.InProgress, RemediationStatus.PendingVerification, RemediationStatus.InProgress,
            RemediationStatus.PendingVerification, RemediationStatus.Resolved, RemediationStatus.Reopened], reopened.History.Select(h => h.To).ToArray());

        // Riwayat dan audit tidak dapat diubah.
        await Assert.ThrowsAnyAsync<Exception>(() => TestSeed.ExecuteAsync(_ws, "UPDATE remediation_status_history SET reason = 'x'"));
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'remediation.verified'"));
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'remediation.reopened'"));
    }

    [Fact]
    public async Task Accepted_risk_needs_owner_and_future_review_and_marks_findings()
    {
        var service = _ws.Get<RemediationService>();
        var target = _findings[2];
        await ConfirmAsync(target);
        var task = await service.CreateAsync(new NewRemediationTask(_project.Id, "Kunci tertanam di konfigurasi", null, null, RemediationPriority.Medium, null, [target.Id]));
        await Assert.ThrowsAsync<DomainRuleException>(() => service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.AcceptedRisk,
            "Sistem dipensiunkan kuartal depan.", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(60)))));
        await Assert.ThrowsAsync<DomainRuleException>(() => service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.AcceptedRisk,
            "Sistem dipensiunkan kuartal depan.", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), "Kepala TI")));
        var accepted = await service.ChangeStatusAsync(new RemediationStatusChange(task.Task.Id, RemediationStatus.AcceptedRisk,
            "Sistem dipensiunkan kuartal depan; akses dibatasi VPN.", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(60)), "Kepala TI"));
        Assert.Equal(RemediationStatus.AcceptedRisk, accepted.Task.Status);
        Assert.Equal("Kepala TI", accepted.Task.Assignee);
        Assert.Equal(ValidationStatus.RiskAccepted, StatusOf(target.Id));
    }

    [Fact]
    public async Task Report_separates_validated_unverified_and_ai_redacts_and_exports_all_formats()
    {
        var confirmed = _findings[0];
        await ConfirmAsync(confirmed, "Direproduksi; kredensial password = \"Rahasia123!\" terlihat di log uji.");
        await _ws.Get<ValidationService>().DecideAsync(new ValidationCommand(_findings[1].Id, ValidationStatus.FalsePositive, "Kode uji yang tidak dikirim ke produksi.", []));
        await _ws.Get<RemediationService>().CreateAsync(new NewRemediationTask(_project.Id, "Perbaiki query login", null, "Tim Backend", RemediationPriority.High, null, [confirmed.Id]));

        var reports = _ws.Get<ReportService>();
        Assert.Equal([ReportFormat.Pdf, ReportFormat.Docx, ReportFormat.Json, ReportFormat.Csv], reports.SupportedFormats);
        var report = await reports.CreateAsync(_project.Id, ReportTemplate.Technical, "Asesmen keamanan Portal Akademik");
        var custom = ReportCustomization.For(ReportTemplate.Technical, report.Title) with { Organization = "Biro TI", PreparedBy = "Samin" };

        // Pratinjau tidak menyimpan versi.
        var preview = await reports.PreviewAsync(report.Id, custom);
        Assert.Empty(await reports.VersionsAsync(report.Id));
        Assert.Equal(17, preview.Document.Sections.Count);
        Assert.Equal((1, 0, _findings.Count - 2), (preview.Document.Counts.Validated, preview.Document.Counts.Rejected, preview.Document.Counts.Unverified));

        var v1 = await reports.GenerateVersionAsync(report.Id, custom);
        Assert.Equal(1, v1.VersionNo);
        var frozen = await reports.GetVersionAsync(v1.Id);
        Assert.Equal(v1.ContentSha256, frozen.ContentSha256);
        var json = ReportService.Serialize(frozen.Document);
        Assert.DoesNotContain("Rahasia123!", json, StringComparison.Ordinal);
        Assert.DoesNotContain(_ws.WorkspaceRoot, json, StringComparison.Ordinal);
        Assert.Contains("secrets", frozen.Document.RedactionsApplied);
        var detail = frozen.Document.Sections.Single(s => s.Section == ReportSection.DetailedFindings);
        Assert.Contains(detail.Blocks, b => b.Kind == BlockKind.Callout && b.Tone == "unverified");
        Assert.Contains(detail.Blocks, b => b.Kind == BlockKind.Heading && b.Text!.StartsWith("Validated by a human (1)", StringComparison.Ordinal));
        Assert.Equal(ReportFindingGroup.Validated, frozen.Document.Findings[0].Group);
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, $"SELECT count(*) FROM report_version_items WHERE version_id = '{v1.Id}' AND section = 'validated' AND decision_id IS NOT NULL"));

        // Ekspor keempat format dari isi beku yang sama.
        var pdf = await reports.ExportAsync(v1.Id, ReportFormat.Pdf);
        using (var doc = PdfDocument.Open(pdf.AbsolutePath))
        {
            var text = string.Join('\n', doc.GetPages().Select(p => p.Text));
            Assert.True(doc.NumberOfPages >= 8, $"halaman {doc.NumberOfPages}");
            Assert.Contains("Asesmen keamanan Portal Akademik", text, StringComparison.Ordinal);
            Assert.Contains("AI analysis disclosure", text, StringComparison.Ordinal);
            Assert.Contains("Not verified", text, StringComparison.Ordinal);
            Assert.Contains($"Page 2 of {doc.NumberOfPages}", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Rahasia123!", text, StringComparison.Ordinal);
            Assert.Equal(report.Title, doc.Information.Title);
            Assert.NotEmpty(doc.GetPage(1).GetImages());
        }

        var docx = await reports.ExportAsync(v1.Id, ReportFormat.Docx);
        using (var word = WordprocessingDocument.Open(docx.AbsolutePath, false))
        {
            var body = word.MainDocumentPart!.Document.Body!.InnerText;
            Assert.Contains("Security finding details", body, StringComparison.Ordinal);
            Assert.Contains("AI · hypothesis, not evidence", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Rahasia123!", body, StringComparison.Ordinal);
            Assert.Single(word.MainDocumentPart.ImageParts);
            Assert.Equal(16, word.MainDocumentPart.Document.Body.Descendants<DocumentFormat.OpenXml.Wordprocessing.ParagraphStyleId>().Count(s => s.Val == "Heading1"));
        }
        using (var zip = ZipFile.OpenRead(docx.AbsolutePath))
        {
            Assert.Contains(zip.Entries, e => e.FullName == "word/document.xml");
        }

        var jsonExport = await reports.ExportAsync(v1.Id, ReportFormat.Json);
        var root = JsonNode.Parse(await File.ReadAllTextAsync(jsonExport.AbsolutePath))!;
        Assert.Equal(v1.ContentSha256, root["contentSha256"]!.GetValue<string>());
        Assert.Equal("validated", root["document"]!["findings"]![0]!["group"]!.GetValue<string>());

        var csv = await reports.ExportAsync(v1.Id, ReportFormat.Csv);
        var bytes = await File.ReadAllBytesAsync(csv.AbsolutePath);
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("key,title,group,validation_status", lines[0], StringComparison.Ordinal);
        Assert.Equal(_findings.Count - 1, lines.Length - 1);
        Assert.Contains("Validated by a human", lines[1], StringComparison.Ordinal);
        Assert.Equal("\"'=HYPERLINK(\"\"http://x\"\")\"", CyberNalar.Infrastructure.Reports.Renderers.CsvReportRenderer.Escape("=HYPERLINK(\"http://x\")"));
        Assert.Equal("'-1+1", CyberNalar.Infrastructure.Reports.Renderers.CsvReportRenderer.Escape("-1+1"));

        var history = await reports.ExportsAsync(report.Id);
        Assert.Equal(4, history.Count);
        Assert.All(history, e => Assert.Equal(64, e.FileSha256!.Length));
        Assert.Equal(4, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'report.exported'"));

        // Versi kedua dengan kustomisasi berbeda; versi pertama tidak berubah.
        var v2 = await reports.GenerateVersionAsync(report.Id, custom with { IncludeUnverified = false, IncludeAiHypotheses = false });
        Assert.Equal(2, v2.VersionNo);
        Assert.Equal(1, (await reports.GetVersionAsync(v2.Id)).Document.Counts.Total);
        Assert.Equal(v1.ContentSha256, (await reports.GetVersionAsync(v1.Id)).ContentSha256);
        await Assert.ThrowsAnyAsync<Exception>(() => TestSeed.ExecuteAsync(_ws, $"UPDATE report_versions SET content_json = '{{}}' WHERE id = '{v1.Id}'"));
    }

    [Fact]
    public async Task Dashboard_metrics_come_from_persisted_data()
    {
        var empty = await _ws.Get<IDashboardQueries>().GetAsync(_project.Id, DateOnly.FromDateTime(DateTime.UtcNow));
        Assert.Equal(_findings.Count, empty.FindingCount);
        Assert.Equal(_findings.Count, empty.Unresolved);
        Assert.Equal(0, empty.Coverage.FindingsDecided);
        Assert.Equal((1, 1, 1), (empty.Coverage.Assets, empty.Coverage.AssetsWithImports, empty.Coverage.AssessmentsWithImports));

        await ConfirmAsync(_findings[0]);
        await _ws.Get<ValidationService>().DecideAsync(new ValidationCommand(_findings[1].Id, ValidationStatus.FalsePositive, "Kode uji yang tidak dikirim ke produksi.", []));
        await _ws.Get<RemediationService>().CreateAsync(new NewRemediationTask(_project.Id, "Perbaiki query", null, null, RemediationPriority.High,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)), [_findings[0].Id]));
        var snapshot = await _ws.Get<IDashboardQueries>().GetAsync(_project.Id, DateOnly.FromDateTime(DateTime.UtcNow));
        Assert.Equal(_findings.Count - 1, snapshot.Unresolved);
        Assert.Equal(2, snapshot.Coverage.FindingsDecided);
        Assert.Equal(1, snapshot.RemediationByStatus[RemediationStatus.Open]);
        Assert.Equal(1, snapshot.RemediationOverdue);
        Assert.Equal(0, snapshot.Ai.FindingsAnalyzed);
        Assert.Contains(snapshot.Activity, a => a.Action == "remediation.created");
        Assert.True(snapshot.ActivityLast7Days >= 3);
    }
}
