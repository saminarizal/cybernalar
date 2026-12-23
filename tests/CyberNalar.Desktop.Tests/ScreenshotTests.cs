using Avalonia.Headless.XUnit;
using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Remediation;
using CyberNalar.Application.Reports;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.ViewModels.Pages;
using CyberNalar.Domain.Ai;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;
using CyberNalar.Domain.Reports;
using CyberNalar.Domain.Scopes;
using CyberNalar.Infrastructure.Persistence;

namespace CyberNalar.Desktop.Tests;

/// <summary>
/// Merender layar utama pada tiga ukuran jendela dan dua tema, lalu menyimpan PNG untuk dibandingkan
/// dengan frame Figma (halaman "06 — Desktop screens · hi-fi"). Data proyek dibuat lewat use case;
/// temuan disisipkan sebagai fixture uji karena importer belum ada.
/// </summary>
public class ScreenshotTests
{
    public static TheoryData<int, int, string> Viewports => new()
    {
        { 1280, 800, "dark" }, { 1440, 900, "dark" }, { 1920, 1080, "dark" },
        { 1280, 800, "light" }, { 1440, 900, "light" }, { 1920, 1080, "light" },
    };

    [AvaloniaTheory]
    [MemberData(nameof(Viewports))]
    public async Task Main_screens_render_at_viewport(int width, int height, string theme)
    {
        var session = await UiSession.StartAsync();
        try
        {
            await session.Get<ThemeService>().SetAsync(theme == "light" ? ThemePreference.Light : ThemePreference.Dark);
            session.Resize(width, height);
            string Name(string screen) => $"{screen}-{theme}-{width}x{height}";

            session.Capture(Name("02-welcome"));
            session.Root.ShowOnboarding();
            ((OnboardingViewModel)session.Root.Content!).NextCommand.Execute(null);
            session.Capture(Name("03-onboarding"));
            session.Root.ShowWorkspaceSetup();
            session.Capture(Name("04-workspace-setup"));

            await session.CreateWorkspaceThroughUiAsync();
            session.Capture(Name("05-dashboard-empty"));

            var (projectId, assessmentId) = await SeedAsync(session);
            var shell = session.Shell;
            await shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "dashboard"));
            session.Capture(Name("05-dashboard"));
            await shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "projects"));
            session.Capture(Name("06-projects"));
            await ((ProjectListViewModel)shell.CurrentPage!).NewProjectCommand.ExecuteAsync(null);
            session.Capture(Name("07-create-project"));

            var nav = session.Get<INavigationService>();
            await nav.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(projectId, ProjectTab.Scope));
            session.Capture(Name("08-project-scope"));
            await nav.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(projectId, ProjectTab.Assets));
            session.Capture(Name("08-project-assets"));
            await nav.NavigateAsync<AssessmentEditorViewModel>(projectId);
            session.Capture(Name("09-assessment-new"));
            await nav.NavigateAsync<ImportViewModel>(assessmentId);
            session.Capture(Name("10-import"));
            await shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "findings"));
            var findings = (FindingsViewModel)shell.CurrentPage!;
            session.Capture(Name("12-findings"));
            await nav.NavigateAsync<FindingDetailViewModel>(findings.Items.OfType<FindingItemViewModel>().First().Id);
            session.Capture(Name("13-finding-detail"));
            await shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "evidence"));
            session.Capture(Name("14-evidence"));
            await shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "assessments"));
            session.Capture(Name("21-assessment-history"));
            await shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "settings"));
            session.Capture(Name("24-preferences"));

            // Layar AI. Analisis di bawah adalah fixture uji yang ditulis langsung ke repositori (bukan keluaran model).
            var firstFinding = findings.Items.OfType<FindingItemViewModel>().First().Id;
            await SeedAiFixtureAsync(session, projectId, firstFinding);
            await nav.NavigateAsync<AiAnalystViewModel>(new AiTarget(projectId, firstFinding));
            session.Capture(Name("15-ai-analyst"));
            await nav.NavigateAsync<AiValidationReviewViewModel>(new AiTarget(projectId, firstFinding));
            session.Capture(Name("16-ai-validation-review"));
            await shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "knowledge"));
            session.Capture(Name("17-knowledge-base"));
            await nav.NavigateAsync<AiModelSettingsViewModel>(projectId);
            session.Capture(Name("22-ai-model-settings"));

            // Remediasi dan laporan: keputusan validasi, item remediasi, dan versi laporan dibuat lewat use case.
            var taskId = await SeedRemediationAsync(session, projectId);
            await shell.NavigateCommand.ExecuteAsync(shell.NavItems.First(n => n.Key == "dashboard"));
            session.Capture(Name("05-dashboard-remediation"));
            await nav.NavigateAsync<RemediationBoardViewModel>(projectId);
            session.Capture(Name("18-remediation"));
            await nav.NavigateAsync<RemediationTaskViewModel>(new RemediationTarget(projectId, taskId));
            session.Capture(Name("18-remediation-task"));
            await nav.NavigateAsync<ReportBuilderViewModel>(projectId);
            session.Capture(Name("19-report-builder"));
            var builder = (ReportBuilderViewModel)shell.CurrentPage!;
            await builder.PreviewCommand.ExecuteAsync(null);
            session.Capture(Name("20-report-preview-draft"));
            var preview = (ReportPreviewViewModel)shell.CurrentPage!;
            await preview.SaveVersionCommand.ExecuteAsync(null);
            await preview.ExportPdfCommand.ExecuteAsync(null);
            await session.WaitForAsync(() => preview.Exports.Count > 0, "export history");
            session.Capture(Name("20-report-preview"));
            if (width == 1440 && theme == "light")
            {
                // Berkas ekspor nyata dari versi beku, disalin ke folder artefak untuk diperiksa secara visual.
                await preview.ExportDocxCommand.ExecuteAsync(null);
                await session.WaitForAsync(() => preview.Exports.Count > 1, "DOCX export");
                var shotDir = Path.GetDirectoryName(session.Capture(Name("20-report-preview-exported")))!;
                foreach (var row in preview.Exports)
                {
                    File.Copy(row.AbsolutePath, Path.Combine(shotDir, "report-export" + Path.GetExtension(row.AbsolutePath)), overwrite: true);
                }
            }

            shell.Search.Open();
            shell.Search.Query = "sql";
            await session.WaitForAsync(() => shell.Search.Results.Count > 0, "search results");
            session.Capture(Name("31-command-palette"));
            shell.Search.IsOpen = false;

            var confirm = session.Get<DialogService>().ConfirmAsync("Archive project?", "Archived projects cannot receive new assets, scope, or assessments. The data and its history are kept.", "Archive", destructive: true);
            session.Capture(Name("31-modal-destructive"));
            session.Root.Dialogs.Current!.Complete(false);
            Assert.False(await confirm);
        }
        finally
        {
            await session.DisposeAsync();
            session.DeleteData();
        }
    }

    internal static async Task SeedAiFixtureAsync(UiSession session, string projectId, string findingId)
    {
        var repo = session.Get<IAiRepository>();
        var now = session.Get<IClock>().UtcNow;
        var modelId = await repo.EnsureModelAsync("fixture-uji", "127.0.0.1:11434", "llm_analyst", "ollama", AiLocality.Local, "127.0.0.1:11434", now);
        var output = new JsonObject
        {
            ["summary"] = "Test fixture: the SQL string is built from a request parameter.",
            ["observed_evidence"] = new JsonArray(new JsonObject { ["evidence_id"] = "E1", ["statement"] = "The tool result reports string-based query construction.", ["support_ratio"] = 0.8 }),
            ["inferences"] = new JsonArray(new JsonObject { ["statement"] = "The value probably comes from user input.", ["confidence"] = "medium", ["based_on"] = new JsonArray("E1"), ["grounded"] = true }),
            ["assessment"] = new JsonObject { ["hypothesis"] = "likely_true_positive", ["rationale"] = "No parameterization is visible.", ["based_on"] = new JsonArray("E1"), ["grounded"] = true },
            ["remediation"] = new JsonArray(new JsonObject { ["step"] = "Use a parameterized query.", ["based_on"] = new JsonArray("R1"), ["referenced"] = true }),
            ["references_used"] = new JsonArray("R1"),
            ["missing_information"] = new JsonArray("Origin of the input value."),
            ["limitations"] = new JsonArray("Test fixture, not model output."),
        };
        var grounding = new JsonObject { ["grounded"] = true, ["citation_validity"] = 1.0, ["flags"] = new JsonArray(), ["rejected_items"] = new JsonArray() };
        await repo.SaveAnalysisAsync(new NewAiAnalysis(Guid.CreateVersion7().ToString(), findingId, null, null, projectId, modelId, "finding_analysis", "completed",
            "likely_true_positive", "evidence_citation", output["summary"]!.GetValue<string>(), output.ToJsonString(), grounding.ToJsonString(), null, null,
            "cn-ai-2026.12.1", new string('0', 64), "kb-fixture", new string('a', 64), 7, "0.3.0", false, null, null, 1, null, now,
            [new AiReferenceView("R1", "chunk-1", "owasp-cheatsheets", "fixture", "Query Parameterization Cheat Sheet", "Prepared statements",
                "https://cheatsheetseries.owasp.org/cheatsheets/Query_Parameterization_Cheat_Sheet.html", "CC BY-SA 4.0", 0.5, true)]));
    }

    /// <summary>Dua temuan dikonfirmasi analis dengan bukti; dua item remediasi (satu dikerjakan 40%).</summary>
    internal static async Task<string> SeedRemediationAsync(UiSession session, string projectId)
    {
        var items = (await session.Get<IFindingQueries>().ListAsync(new Application.ReadModels.FindingQuery { ProjectId = projectId })).Items;
        var evidence = session.Get<EvidenceService>();
        var validation = session.Get<ValidationService>();
        foreach (var f in items.Take(2))
        {
            await evidence.AddNoteAsync(f.Id, $"Reproduced {f.DisplayKey} in the authorized test environment.", false);
            var ev = (await session.Get<IEvidenceRepository>().ListAsync(new EvidenceQuery { FindingId = f.Id })).Select(e => e.Id).First();
            await validation.DecideAsync(new ValidationCommand(f.Id, ValidationStatus.Confirmed, "Reproduced manually in the test environment.", [ev]));
        }
        var remediation = session.Get<RemediationService>();
        var today = session.Get<IClock>().Today;
        var first = await remediation.CreateAsync(new NewRemediationTask(projectId, "Replace the dynamic query with a prepared statement", "Use bound parameters in the user module.",
            "Backend team", RemediationPriority.Critical, today.AddDays(7), [items[0].Id]));
        await remediation.ChangeStatusAsync(new RemediationStatusChange(first.Task.Id, RemediationStatus.InProgress, "Work started"));
        await remediation.AddNoteAsync(first.Task.Id, "User module done; the report module still uses SQL strings.", 40);
        await remediation.CreateAsync(new NewRemediationTask(projectId, "Update vulnerable dependencies", null, "Platform team", RemediationPriority.High, today.AddDays(14), [items[1].Id]));
        return first.Task.Id;
    }

    /// <summary>Dua proyek dengan aset, cakupan, asesmen; lima temuan fixture dan satu catatan bukti.</summary>
    internal static async Task<(string ProjectId, string AssessmentId)> SeedAsync(UiSession session)
    {
        var today = session.Get<IClock>().Today;
        var projects = session.Get<ProjectService>();
        var project = await projects.CreateAsync(new CreateProjectCommand("Academic Portal", "IT Office", "Repository and web application", "Head of IT Office",
            today.AddDays(-19), today.AddDays(4), [AssessmentType.Sast, AssessmentType.Sca], null, true,
            new InitialAsset(AssetType.SourceRepository, "portal-akademik", "git.example.edu/it-office/academic-portal")));
        await projects.CreateAsync(new CreateProjectCommand("SIAKAD Mobile API", "Data Center", "API", "Head of Data Center",
            today.AddDays(-3), today.AddDays(40), [AssessmentType.Dast], null, true,
            new InitialAsset(AssetType.Api, "siakad-api", "https://api.siakad.example.edu/v1/")));
        var assets = session.Get<AssetService>();
        await assets.RegisterAsync(new RegisterAssetCommand(project.Id, AssetType.DependencyManifest, "requirements.txt", "requirements.txt", null, null));
        var auth = (await session.Get<IAuthorizationRepository>().ListByProjectAsync(project.Id))[0];
        var repo = (await session.Get<IAssetRepository>().ListByProjectAsync(project.Id)).First(a => a.Type == AssetType.SourceRepository);
        var scopes = session.Get<ScopeService>();
        var include = await scopes.AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, repo.Id, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        var exclude = await scopes.AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, repo.Id, ScopeRuleType.Exclude, ScopePatternKind.PathGlob, "src/tests/**", "Test code"));
        var assessment = await session.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST release 2.4", AssessmentDomain.Sast, null, false, [include.Id, exclude.Id]));

        var rows = new (string Key, string Title, string Severity, string Location)[]
        {
            ("FND-0001", "SQL injection in the id parameter", "critical", "src/api/user.py:42"),
            ("FND-0002", "Dependency with a CVE in KEV", "high", "requirements.txt:12"),
            ("FND-0003", "Missing security headers", "high", "src/web/middleware.py:10"),
            ("FND-0004", "Hard-coded credentials in configuration", "medium", "config/settings.py:8"),
            ("FND-0005", "Weak input validation on upload", "low", "src/upload/handler.py:77"),
        };
        await using (var c = await WorkspaceDatabase.OpenAsync(new WorkspaceLayout(session.WorkspaceRoot).DatabasePath))
        {
            foreach (var (key, title, severity, location) in rows)
            {
                await using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO findings (id, project_id, first_assessment_id, display_key, fingerprint, finding_type, title, description, primary_location, reported_severity, first_seen_at, last_seen_at)
                    VALUES ($id, $p, $a, $k, $fp, 'code', $t, 'Fixture uji tangkapan layar.', $l, $s, $now, $now)
                    """;
                cmd.Parameters.AddWithValue("$id", Guid.CreateVersion7().ToString());
                cmd.Parameters.AddWithValue("$p", project.Id);
                cmd.Parameters.AddWithValue("$a", assessment.Id);
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$fp", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))));
                cmd.Parameters.AddWithValue("$t", title);
                cmd.Parameters.AddWithValue("$l", location);
                cmd.Parameters.AddWithValue("$s", severity);
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture));
                await cmd.ExecuteNonQueryAsync();
            }
        }
        var first = (await session.Get<IFindingQueries>().ListAsync(new Application.ReadModels.FindingQuery { ProjectId = project.Id })).Items[0];
        await session.Get<EvidenceService>().AddNoteAsync(first.Id, "The id parameter is used directly in the SQL query without parameterization.", false);
        return (project.Id, assessment.Id);
    }
}
