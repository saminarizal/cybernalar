using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Scopes;
using CyberNalar.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Tests.Infrastructure;

public class WorkspacePersistenceTests
{
    [Fact]
    public async Task New_workspace_is_migrated_and_intact()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var info = await ws.Get<IDatabaseMaintenance>().GetInfoAsync();
        Assert.True(info.IntegrityOk);
        Assert.Equal(1, info.SchemaVersion);
        Assert.Single(info.Migrations);
        Assert.Equal(1, await TestSeed.ScalarAsync(ws, "SELECT count(*) FROM workspaces"));
        Assert.Equal(1, await TestSeed.ScalarAsync(ws, "SELECT count(*) FROM users"));
    }

    [Fact]
    public async Task Data_survives_application_restart()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync();

        await ws.RestartAsync();
        var reopened = await ws.Get<WorkspaceSetupService>().TryOpenLastAsync();
        Assert.NotNull(reopened);
        Assert.Equal("Uji", reopened.Name);
        var list = await ws.Get<IProjectRepository>().ListAsync(ProjectFilter.All);
        var summary = Assert.Single(list);
        Assert.Equal(project.Id, summary.Project.Id);
        Assert.Equal(1, summary.AssetCount);
        Assert.True(summary.HasActiveAuthorization);
    }

    [Fact]
    public async Task Opening_a_folder_without_workspace_fails_clearly()
    {
        await using var ws = await TestWorkspace.CreateAsync(createWorkspace: false);
        var empty = Path.Combine(ws.DataRoot, "kosong");
        Directory.CreateDirectory(empty);
        await Assert.ThrowsAsync<DomainRuleException>(() => ws.Get<WorkspaceSetupService>().OpenAsync(empty));
    }

    [Fact]
    public async Task Pending_migration_check_rejects_tampered_history()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        await TestSeed.ExecuteAsync(ws, "UPDATE schema_migrations SET checksum = '" + new string('0', 64) + "'");
        await ws.RestartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => ws.Get<WorkspaceSetupService>().OpenAsync(ws.WorkspaceRoot));
    }
}

public class ProjectPersistenceTests
{
    [Fact]
    public async Task Project_requires_authorization_statement()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var today = ws.Get<IClock>().Today;
        await Assert.ThrowsAsync<DomainRuleException>(() => ws.Get<ProjectService>().CreateAsync(
            new CreateProjectCommand("Portal", "Biro TI", null, "Kepala", today, today.AddDays(5), [AssessmentType.Sast], null, false)));
        Assert.Equal(0, await TestSeed.ScalarAsync(ws, "SELECT count(*) FROM projects"));
    }

    [Fact]
    public async Task Invalid_first_asset_leaves_no_partial_project()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var today = ws.Get<IClock>().Today;
        await Assert.ThrowsAsync<DomainRuleException>(() => ws.Get<ProjectService>().CreateAsync(
            new CreateProjectCommand("Portal", "Biro TI", null, "Kepala", today, today.AddDays(5), [AssessmentType.Dast], null, true,
                new InitialAsset(AssetType.WebApplication, "portal", "staging.example.ac.id"))));
        Assert.Equal(0, await TestSeed.ScalarAsync(ws, "SELECT count(*) FROM projects"));
        Assert.Equal(0, await TestSeed.ScalarAsync(ws, "SELECT count(*) FROM assessment_authorizations"));
    }

    [Fact]
    public async Task Project_names_are_unique_per_workspace()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        await ws.CreateProjectAsync("Portal");
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => ws.CreateProjectAsync("Portal"));
        Assert.Contains("sudah dipakai", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_change_is_audited_in_an_intact_chain()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        await ws.CreateProjectAsync();
        var actions = new List<string>();
        await using (var c = await ws.OpenRawAsync())
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT action FROM audit_logs ORDER BY seq";
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                actions.Add(r.GetString(0));
            }
        }
        Assert.Equal(["workspace.created", "project.created", "authorization.recorded", "asset.registered"], actions);
        var audit = await ws.Get<IDatabaseMaintenance>().VerifyAuditChainAsync();
        Assert.True(audit.IsIntact);
        Assert.Equal(4, audit.EntryCount);
    }

    [Fact]
    public async Task Audit_rows_cannot_be_updated()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        await Assert.ThrowsAsync<SqliteException>(() => TestSeed.ExecuteAsync(ws, "UPDATE audit_logs SET action = 'x'"));
    }

    [Fact]
    public async Task Audit_tampering_outside_the_app_is_detected()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        await ws.CreateProjectAsync();
        await TestSeed.ExecuteAsync(ws, "DROP TRIGGER trg_audit_no_update; UPDATE audit_logs SET action = 'project.deleted' WHERE seq = 2;");
        var audit = await ws.Get<IDatabaseMaintenance>().VerifyAuditChainAsync();
        Assert.False(audit.IsIntact);
        Assert.Equal(2, audit.FirstBrokenSeq);
    }

    [Fact]
    public async Task Archived_project_accepts_no_new_assets()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync();
        await ws.Get<ProjectService>().ArchiveAsync(project.Id);
        await Assert.ThrowsAsync<DomainRuleException>(() => ws.Get<AssetService>().RegisterAsync(
            new RegisterAssetCommand(project.Id, AssetType.Api, "api", "https://api.example.ac.id/v1/", null, null)));
        var archived = await ws.Get<IProjectRepository>().ListAsync(ProjectFilter.Archived);
        Assert.Single(archived);
    }
}

public class ScopeAndAssessmentTests
{
    [Fact]
    public async Task Scope_pattern_must_fit_asset_type()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync();
        var auth = Assert.Single(await ws.Get<IAuthorizationRepository>().ListByProjectAsync(project.Id));
        var repo = Assert.Single(await ws.Get<IAssetRepository>().ListByProjectAsync(project.Id));
        var scopes = ws.Get<ScopeService>();

        await Assert.ThrowsAsync<DomainRuleException>(() => scopes.AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, repo.Id, ScopeRuleType.Include, ScopePatternKind.UrlPrefix, "https://x.example.ac.id/", null)));
        await scopes.AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, repo.Id, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        await scopes.AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, repo.Id, ScopeRuleType.Exclude, ScopePatternKind.PathGlob, "src/tests/**", "Kode uji"));

        var rules = await ws.Get<IScopeRuleRepository>().ListByProjectAsync(project.Id);
        Assert.Equal(2, rules.Count);
        Assert.Equal(ScopeDecision.OutOfScope, ScopeEvaluator.Decide(rules, ScopePatternKind.PathGlob, "src/tests/a.py"));
    }

    [Fact]
    public async Task Assessment_requires_authorization_for_its_domain()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync("Portal", AssessmentType.Sast);
        var service = ws.Get<AssessmentService>();
        await Assert.ThrowsAsync<DomainRuleException>(() => service.CreateAsync(new CreateAssessmentCommand(project.Id, "DAST staging", AssessmentDomain.Dast, null, false, [])));
        var created = await service.CreateAsync(new CreateAssessmentCommand(project.Id, "SAST rilis 2.4", AssessmentDomain.Sast, null, false, []));
        var summary = Assert.Single(await ws.Get<IAssessmentRepository>().ListAsync(project.Id));
        Assert.Equal(created.Id, summary.Assessment.Id);
        Assert.Equal(AssessmentStatus.Draft, summary.Assessment.Status);
        Assert.Equal(0, summary.FindingCount);
    }

    [Fact]
    public async Task Revoked_authorization_blocks_new_scope_and_assessments()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync();
        var auth = Assert.Single(await ws.Get<IAuthorizationRepository>().ListByProjectAsync(project.Id));
        await ws.Get<ProjectService>().RevokeAuthorizationAsync(auth.Id);
        await Assert.ThrowsAsync<DomainRuleException>(() => ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, null, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST", AssessmentDomain.Sast, null, false, [])));
    }
}

public class FindingAndEvidenceTests
{
    private static async Task<(TestWorkspace Ws, string ProjectId, string[] Findings)> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync();
        var project = await ws.CreateProjectAsync();
        var assessment = await ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST rilis 2.4", AssessmentDomain.Sast, null, false, []));
        var ids = new[]
        {
            await TestSeed.InsertFindingAsync(ws, project.Id, assessment.Id, "FND-0001", "SQL injection pada parameter id", Severity.Critical, "src/api/user.py:42"),
            await TestSeed.InsertFindingAsync(ws, project.Id, assessment.Id, "FND-0002", "Kredensial tertanam di konfigurasi", Severity.Medium, "config/settings.py:8"),
            await TestSeed.InsertFindingAsync(ws, project.Id, assessment.Id, "FND-0003", "Validasi input lemah pada unggahan", Severity.Low, "src/upload/handler.py:77"),
        };
        return (ws, project.Id, ids);
    }

    [Fact]
    public async Task Finding_queries_filter_sort_and_count()
    {
        var (ws, projectId, _) = await SeedAsync();
        await using var _ws = ws;
        var queries = ws.Get<IFindingQueries>();

        var all = await queries.ListAsync(new FindingQuery { ProjectId = projectId });
        Assert.Equal(3, all.Total);
        Assert.Equal(Severity.Critical, all.Items[0].Severity);
        Assert.All(all.Items, i => Assert.Equal(ValidationStatus.NotValidated, i.Validation));
        Assert.All(all.Items, i => Assert.Null(i.Hypothesis));

        var critical = await queries.ListAsync(new FindingQuery { Severities = [Severity.Critical] });
        Assert.Equal("FND-0001", Assert.Single(critical.Items).DisplayKey);

        var text = await queries.ListAsync(new FindingQuery { Text = "upload" });
        Assert.Single(text.Items);

        var wildcard = await queries.ListAsync(new FindingQuery { Text = "%" });
        Assert.Empty(wildcard.Items);

        var page = await queries.ListAsync(new FindingQuery { Limit = 2, Offset = 2 });
        Assert.Equal(3, page.Total);
        Assert.Single(page.Items);
    }

    [Fact]
    public async Task Dashboard_and_search_read_real_rows()
    {
        var (ws, _, _) = await SeedAsync();
        await using var _ws = ws;
        var snapshot = await ws.Get<IDashboardQueries>().GetAsync(null, ws.Get<IClock>().Today);
        Assert.Equal(1, snapshot.ActiveProjects);
        Assert.Equal(1, snapshot.AssessmentCount);
        Assert.Equal(3, snapshot.FindingCount);
        Assert.Equal(1, snapshot.BySeverity[Severity.Critical]);
        Assert.Equal(3, snapshot.ByValidation[ValidationStatus.NotValidated]);

        var results = await ws.Get<ISearchQueries>().SearchAsync("sql", 10);
        Assert.Contains(results, r => r.Kind == SearchResultKind.Finding && r.Title.StartsWith("SQL injection", StringComparison.Ordinal));
        var projects = await ws.Get<ISearchQueries>().SearchAsync("portal", 10);
        Assert.Contains(projects, r => r.Kind == SearchResultKind.Project);
        Assert.Contains(projects, r => r.Kind == SearchResultKind.Asset);
    }

    [Fact]
    public async Task Evidence_note_attachment_and_integrity()
    {
        var (ws, _, findings) = await SeedAsync();
        await using var _ws = ws;
        var evidence = ws.Get<EvidenceService>();
        await Assert.ThrowsAsync<DomainRuleException>(() => evidence.AddNoteAsync(findings[0], "   ", false));
        await evidence.AddNoteAsync(findings[0], "Parameter id dipakai langsung di query.", false);

        var file = Path.Combine(ws.DataRoot, "respons-500.txt");
        await File.WriteAllTextAsync(file, "HTTP/1.1 500 Internal Server Error");
        await evidence.AddAttachmentAsync(findings[0], file, "Respons server", isSensitive: true);

        var items = await ws.Get<IEvidenceRepository>().ListAsync(new EvidenceQuery { FindingId = findings[0] });
        Assert.Equal(2, items.Count);
        var attachment = Assert.Single(items, i => i.Type == EvidenceType.Attachment);
        Assert.True(attachment.IsSensitive);
        Assert.Equal(EvidenceOrigin.Analyst, attachment.Origin);
        Assert.Equal(IntegrityStatus.Verified, await evidence.VerifyAsync(attachment.Id));

        // Berkas diubah di luar aplikasi: verifikasi harus gagal.
        var stored = new WorkspaceLayout(ws.WorkspaceRoot).Resolve(attachment.StoredPath!);
        File.SetAttributes(stored, FileAttributes.Normal);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(stored, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        await File.WriteAllTextAsync(stored, "diubah");
        Assert.Equal(IntegrityStatus.Failed, await evidence.VerifyAsync(attachment.Id));
        var failed = await ws.Get<IEvidenceRepository>().ListAsync(new EvidenceQuery { OnlyIntegrityFailed = true });
        Assert.Single(failed);
    }

    [Fact]
    public void Workspace_paths_cannot_escape_the_root()
    {
        var layout = new WorkspaceLayout(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ws-escape")));
        Assert.Throws<UnauthorizedAccessException>(() => layout.Resolve("../luar.txt"));
    }
}

public class BackupRestoreTests
{
    [Fact]
    public async Task Plain_backup_restores_previous_state()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        await ws.CreateProjectAsync("Proyek A");
        var maintenance = ws.Get<IDatabaseMaintenance>();
        var backup = await maintenance.CreateBackupAsync(null);
        Assert.False(backup.Encrypted);
        await ws.CreateProjectAsync("Proyek B");

        await maintenance.RestoreAsync(backup.Path, null);

        var names = (await ws.Get<IProjectRepository>().ListAsync(ProjectFilter.All)).Select(p => p.Project.Name).ToList();
        Assert.Equal(["Proyek A"], names);
        Assert.True((await maintenance.VerifyAuditChainAsync()).IsIntact);
        Assert.Contains(await maintenance.ListBackupsAsync(), b => Path.GetFileName(b.Path).StartsWith("pre-restore-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Encrypted_backup_needs_the_right_passphrase()
    {
        await using var ws = await TestWorkspace.CreateAsync();
        await ws.CreateProjectAsync("Proyek A");
        var maintenance = ws.Get<IDatabaseMaintenance>();
        var backup = await maintenance.CreateBackupAsync("frasa-sandi-yang-panjang");
        Assert.True(backup.Encrypted);
        Assert.EndsWith(".cnbak", backup.Path, StringComparison.Ordinal);
        Assert.DoesNotContain("SQLite format", await File.ReadAllTextAsync(backup.Path), StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidDataException>(() => maintenance.RestoreAsync(backup.Path, "frasa-sandi-yang-salah"));
        await Assert.ThrowsAsync<InvalidDataException>(() => maintenance.RestoreAsync(backup.Path, null));
        await maintenance.RestoreAsync(backup.Path, "frasa-sandi-yang-panjang");
        Assert.Single(await ws.Get<IProjectRepository>().ListAsync(ProjectFilter.All));
    }

    [Fact]
    public async Task Backup_from_another_workspace_is_rejected()
    {
        await using var other = await TestWorkspace.CreateAsync();
        var foreign = await other.Get<IDatabaseMaintenance>().CreateBackupAsync(null);
        await using var ws = await TestWorkspace.CreateAsync();
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => ws.Get<IDatabaseMaintenance>().RestoreAsync(foreign.Path, null));
        Assert.Contains("workspace lain", ex.Message, StringComparison.Ordinal);
    }
}

public class PreferencesStoreTests
{
    [Fact]
    public async Task Preferences_round_trip_and_survive_corruption()
    {
        await using var ws = await TestWorkspace.CreateAsync(createWorkspace: false);
        var store = ws.Get<IAppPreferencesStore>();
        await store.SaveAsync(store.Current with { Theme = ThemePreference.Light, Density = TableDensity.Compact });
        await ws.RestartAsync();
        Assert.Equal(ThemePreference.Light, ws.Get<IAppPreferencesStore>().Current.Theme);
        Assert.Equal(TableDensity.Compact, ws.Get<IAppPreferencesStore>().Current.Density);

        await File.WriteAllTextAsync(Path.Combine(ws.DataRoot, "config", "preferences.json"), "{ bukan json");
        await ws.RestartAsync();
        Assert.Equal(ThemePreference.Dark, ws.Get<IAppPreferencesStore>().Current.Theme);
    }
}
