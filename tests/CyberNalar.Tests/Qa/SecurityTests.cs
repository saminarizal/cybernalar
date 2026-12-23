using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Reports;
using CyberNalar.Application.Services;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Reports;
using CyberNalar.Tests.Infrastructure;

namespace CyberNalar.Tests.Qa;

/// <summary>
/// Uji keamanan sisi desktop dari rencana QA: masukan berbahaya pada pencarian (SQL), nama berkas ekspor dari judul
/// laporan yang mencoba keluar folder, dan kebocoran rahasia ke log audit atau berkas ekspor.
/// </summary>
public sealed class SecurityTests
{
    [Theory(Timeout = 120_000)]
    [InlineData("'; DROP TABLE findings; --")]
    [InlineData("\" OR 1=1 --")]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("\\")]
    public async Task Hostile_search_text_is_data_not_sql(string text)
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync();
        var assessment = await ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST", AssessmentDomain.Sast, null, false, []));
        await TestSeed.InsertFindingAsync(ws, project.Id, assessment.Id, "FND-0001", "SQL injection pada parameter id", Severity.High, "src/a.py:1");
        await TestSeed.InsertFindingAsync(ws, project.Id, assessment.Id, "FND-0002", "Kredensial tertanam", Severity.Low, "src/b.py:2");
        var page = await ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = project.Id, Text = text });
        Assert.Equal(0, page.Total); // wildcard dan kutip diperlakukan harfiah
        Assert.Equal(2, await TestSeed.ScalarAsync(ws, "SELECT count(*) FROM findings"));
    }

    [Fact(Timeout = 120_000)]
    public async Task Report_title_cannot_steer_the_export_path_outside_the_workspace()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync();
        var reports = ws.Get<ReportService>();
        var title = "../../../luar/" + new string('a', 300) + "\\..\\x:y*?<>|";
        var report = await reports.CreateAsync(project.Id, ReportTemplate.Executive, title[..200]);
        var version = await reports.GenerateVersionAsync(report.Id, ReportCustomization.For(ReportTemplate.Executive, title[..200]));
        var exported = await reports.ExportAsync(version.Id, ReportFormat.Json);
        var root = Path.GetFullPath(Path.Combine(ws.WorkspaceRoot, "exports")) + Path.DirectorySeparatorChar;
        Assert.StartsWith(root, Path.GetFullPath(exported.AbsolutePath), StringComparison.Ordinal);
        Assert.DoesNotContain("..", exported.Export.FilePath!, StringComparison.Ordinal);
    }

    [Fact(Timeout = 120_000)]
    public async Task Secrets_in_findings_and_evidence_do_not_reach_exports_or_audit_log()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync();
        var assessment = await ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST", AssessmentDomain.Sast, null, false, []));
        var id = await TestSeed.InsertFindingAsync(ws, project.Id, assessment.Id, "FND-0001", "Token tertanam ghp_" + new string('A', 36), Severity.High, "src/a.py:1");
        await ws.Get<EvidenceService>().AddNoteAsync(id, "Ditemukan AKIAIOSFODNN7EXAMPLE dan password=Sup3rRahasia! di konfigurasi.", false);
        var reports = ws.Get<ReportService>();
        var report = await reports.CreateAsync(project.Id, ReportTemplate.Technical, "Laporan rahasia");
        var custom = ReportCustomization.For(ReportTemplate.Technical, "Laporan rahasia") with { Evidence = EvidenceDetail.Excerpt };
        var version = await reports.GenerateVersionAsync(report.Id, custom);
        foreach (var format in new[] { ReportFormat.Json, ReportFormat.Csv })
        {
            var text = await File.ReadAllTextAsync((await reports.ExportAsync(version.Id, format)).AbsolutePath);
            Assert.DoesNotContain("AKIAIOSFODNN7EXAMPLE", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Sup3rRahasia!", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ghp_" + new string('A', 36), text, StringComparison.Ordinal);
        }
        Assert.Equal(0, await TestSeed.ScalarAsync(ws, "SELECT count(*) FROM audit_logs WHERE details_json LIKE '%Sup3rRahasia%' OR details_json LIKE '%AKIAIOSFODNN7EXAMPLE%'"));
    }
}
