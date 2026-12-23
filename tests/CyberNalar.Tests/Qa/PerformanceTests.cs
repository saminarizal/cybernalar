using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Reports;
using CyberNalar.Application.Services;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Reports;
using CyberNalar.Infrastructure.Persistence;
using CyberNalar.Tests.Infrastructure;
using Xunit;

namespace CyberNalar.Tests.Qa;

/// <summary>
/// Benchmark sisi desktop dengan volume besar: 2.000 temuan (200 terkonfirmasi dengan bukti). Mengukur waktu dinding
/// dan alokasi memori per operasi, lalu mencetak satu baris `=====PERF {json}` yang diambil dari log CI untuk
/// laporan benchmark (docs/qa). Batas waktu sengaja longgar: uji ini mengukur, bukan menebak target.
/// </summary>
public sealed class PerformanceTests(ITestOutputHelper output)
{
    private const int Findings = 2000;
    private const int Confirmed = 200;

    [Fact(Timeout = 600_000)]
    public async Task Large_workspace_queries_reports_and_exports()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync("Volume besar", AssessmentType.Sast);
        var assessment = await ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST volume", AssessmentDomain.Sast, null, false, []));
        var metrics = new Dictionary<string, object>
        {
            ["os"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            ["arch"] = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
            ["cpus"] = Environment.ProcessorCount,
            ["findings"] = Findings,
            ["confirmed"] = Confirmed,
        };

        async Task<T> Measure<T>(string name, Func<Task<T>> work)
        {
            GC.Collect();
            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            var result = await work();
            watch.Stop();
            metrics[name + "_ms"] = Math.Round(watch.Elapsed.TotalMilliseconds, 1);
            metrics[name + "_alloc_mb"] = Math.Round((GC.GetTotalAllocatedBytes(precise: true) - allocated) / 1048576.0, 1);
            return result;
        }

        await Measure("seed_findings", async () =>
        {
            await using var c = await ws.OpenRawAsync();
            await using var tx = c.BeginTransaction();
            var now = DbValues.Time(DateTimeOffset.UtcNow);
            var severities = new[] { "critical", "high", "medium", "low", "info" };
            for (var i = 0; i < Findings; i++)
            {
                await using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO findings (id, project_id, first_assessment_id, display_key, fingerprint, finding_type, title, description, primary_location, reported_severity, first_seen_at, last_seen_at)
                    VALUES ($id, $p, $a, $k, $fp, 'code', $t, $d, $l, $s, $now, $now)
                    """;
                var key = $"FND-{i:D5}";
                cmd.Parameters.AddWithValue("$id", Guid.CreateVersion7().ToString());
                cmd.Parameters.AddWithValue("$p", project.Id);
                cmd.Parameters.AddWithValue("$a", assessment.Id);
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$fp", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))));
                cmd.Parameters.AddWithValue("$t", $"Temuan volume {i}: query SQL dibangun dari masukan");
                cmd.Parameters.AddWithValue("$d", "Deskripsi uji volume. password=rahasia-" + i.ToString(CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$l", $"src/modul{i % 40}/berkas{i}.py:{i % 300 + 1}");
                cmd.Parameters.AddWithValue("$s", severities[i % severities.Length]);
                cmd.Parameters.AddWithValue("$now", now);
                await cmd.ExecuteNonQueryAsync();
            }
            await tx.CommitAsync();
            return 0;
        });

        var all = (await ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = project.Id, Limit = Findings })).Items;
        Assert.Equal(Findings, all.Count);
        await Measure("confirm_200_with_evidence", async () =>
        {
            var evidence = ws.Get<EvidenceService>();
            var validation = ws.Get<ValidationService>();
            foreach (var f in all.Take(Confirmed))
            {
                await evidence.AddNoteAsync(f.Id, "Direproduksi pada lingkungan uji yang diizinkan.", false);
                var ev = (await ws.Get<IEvidenceRepository>().ListAsync(new EvidenceQuery { FindingId = f.Id }))[0].Id;
                await validation.DecideAsync(new ValidationCommand(f.Id, ValidationStatus.Confirmed, "Direproduksi manual.", [ev]));
            }
            return 0;
        });

        var queries = ws.Get<IFindingQueries>();
        await Measure("findings_page_50", () => queries.ListAsync(new FindingQuery { ProjectId = project.Id, Limit = 50 }));
        await Measure("findings_text_search", () => queries.ListAsync(new FindingQuery { ProjectId = project.Id, Text = "modul7", Limit = 50 }));
        await Measure("findings_filter_confirmed", () => queries.ListAsync(new FindingQuery { ProjectId = project.Id, Validation = ValidationStatus.Confirmed, Limit = 50 }));
        var snapshot = await Measure("dashboard_snapshot", () => ws.Get<IDashboardQueries>().GetAsync(project.Id, DateOnly.FromDateTime(DateTime.UtcNow)));
        Assert.Equal(Findings, snapshot.FindingCount);

        var reports = ws.Get<ReportService>();
        var report = await reports.CreateAsync(project.Id, ReportTemplate.Technical, "Laporan volume");
        var custom = ReportCustomization.For(ReportTemplate.Technical, "Laporan volume");
        var preview = await Measure("report_preview_build", () => reports.PreviewAsync(report.Id, custom));
        Assert.Equal(Findings, preview.Document.Counts.Total);
        var version = await Measure("report_version_freeze", () => reports.GenerateVersionAsync(report.Id, custom));
        foreach (var format in new[] { ReportFormat.Pdf, ReportFormat.Docx, ReportFormat.Json, ReportFormat.Csv })
        {
            var name = "export_" + format.ToString().ToLowerInvariant();
            var exported = await Measure(name, () => reports.ExportAsync(version.Id, format));
            metrics[name + "_bytes"] = exported.Export.SizeBytes ?? 0;
            Assert.DoesNotContain("rahasia-1", await ReadTextIfTextAsync(exported.AbsolutePath, format), StringComparison.Ordinal);
        }

        using var process = Process.GetCurrentProcess();
        process.Refresh();
        metrics["process_peak_working_set_mb"] = Math.Round(process.PeakWorkingSet64 / 1048576.0, 1);
        metrics["managed_heap_mb_after"] = Math.Round(GC.GetTotalMemory(forceFullCollection: true) / 1048576.0, 1);
        var line = "=====PERF " + JsonSerializer.Serialize(metrics);
        output.WriteLine(line);
        Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("CYBERNALAR_QA_DIR") is { Length: > 0 } qaDir)
        {
            Directory.CreateDirectory(qaDir);
            await File.WriteAllTextAsync(Path.Combine(qaDir, "perf-desktop.json"), JsonSerializer.Serialize(metrics));
        }
        Assert.All(metrics.Where(m => m.Key.EndsWith("_ms", StringComparison.Ordinal)), m => Assert.True((double)m.Value < 180_000, $"{m.Key} = {m.Value} ms"));
    }

    private static async Task<string> ReadTextIfTextAsync(string path, ReportFormat format) =>
        format is ReportFormat.Json or ReportFormat.Csv ? await File.ReadAllTextAsync(path) : string.Empty;
}
