using Avalonia.Headless.XUnit;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.ViewModels.Pages;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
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

            shell.Search.Open();
            shell.Search.Query = "sql";
            await session.WaitForAsync(() => shell.Search.Results.Count > 0, "hasil pencarian");
            session.Capture(Name("31-command-palette"));
            shell.Search.IsOpen = false;

            var confirm = session.Get<DialogService>().ConfirmAsync("Arsipkan proyek?", "Proyek yang diarsipkan tidak dapat menerima aset, cakupan, atau asesmen baru.", "Arsipkan", destructive: true);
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

    /// <summary>Dua proyek dengan aset, cakupan, asesmen; lima temuan fixture dan satu catatan bukti.</summary>
    private static async Task<(string ProjectId, string AssessmentId)> SeedAsync(UiSession session)
    {
        var today = session.Get<IClock>().Today;
        var projects = session.Get<ProjectService>();
        var project = await projects.CreateAsync(new CreateProjectCommand("Portal Akademik", "Biro TI", "Repositori dan aplikasi web", "Kepala Biro TI",
            today.AddDays(-19), today.AddDays(4), [AssessmentType.Sast, AssessmentType.Sca], null, true,
            new InitialAsset(AssetType.SourceRepository, "portal-akademik", "git.example.ac.id/biro-ti/portal-akademik")));
        await projects.CreateAsync(new CreateProjectCommand("SIAKAD Mobile API", "Pusat Data", "API", "Kepala Pusat Data",
            today.AddDays(-3), today.AddDays(40), [AssessmentType.Dast], null, true,
            new InitialAsset(AssetType.Api, "siakad-api", "https://api.siakad.example.ac.id/v1/")));
        var assets = session.Get<AssetService>();
        await assets.RegisterAsync(new RegisterAssetCommand(project.Id, AssetType.DependencyManifest, "requirements.txt", "requirements.txt", null, null));
        var auth = (await session.Get<IAuthorizationRepository>().ListByProjectAsync(project.Id))[0];
        var repo = (await session.Get<IAssetRepository>().ListByProjectAsync(project.Id)).First(a => a.Type == AssetType.SourceRepository);
        var scopes = session.Get<ScopeService>();
        var include = await scopes.AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, repo.Id, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        var exclude = await scopes.AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, repo.Id, ScopeRuleType.Exclude, ScopePatternKind.PathGlob, "src/tests/**", "Kode uji"));
        var assessment = await session.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST rilis 2.4", AssessmentDomain.Sast, null, false, [include.Id, exclude.Id]));

        var rows = new (string Key, string Title, string Severity, string Location)[]
        {
            ("FND-0001", "SQL injection pada parameter id", "critical", "src/api/user.py:42"),
            ("FND-0002", "Dependensi dengan CVE di KEV", "high", "requirements.txt:12"),
            ("FND-0003", "Header keamanan tidak ada", "high", "src/web/middleware.py:10"),
            ("FND-0004", "Kredensial tertanam di konfigurasi", "medium", "config/settings.py:8"),
            ("FND-0005", "Validasi input lemah pada unggahan", "low", "src/upload/handler.py:77"),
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
        await session.Get<EvidenceService>().AddNoteAsync(first.Id, "Parameter id dipakai langsung di query SQL tanpa parameterisasi.", false);
        return (project.Id, assessment.Id);
    }
}
