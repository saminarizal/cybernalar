using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Authorizations;
using CyberNalar.Domain.Projects;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

public sealed class ProjectRepository(WorkspaceDatabase db, IClock clock) : IProjectRepository
{
    private const string Columns = "p.id, p.name, p.asset_owner, p.purpose, p.status, p.created_at, p.updated_at, p.archived_at";

    public Task<IReadOnlyList<ProjectSummary>> ListAsync(ProjectFilter filter, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ProjectSummary>>(async c =>
        {
            var where = filter switch { ProjectFilter.Active => "WHERE p.status = 'active'", ProjectFilter.Archived => "WHERE p.status = 'archived'", _ => string.Empty };
            await using var cmd = c.Command($"""
                SELECT {Columns},
                  (SELECT count(*) FROM assets a WHERE a.project_id = p.id),
                  (SELECT count(*) FROM assessments s WHERE s.project_id = p.id),
                  (SELECT count(*) FROM findings f WHERE f.project_id = p.id),
                  (SELECT max(valid_until) FROM authorizations z WHERE z.project_id = p.id AND z.revoked_at IS NULL),
                  (SELECT count(*) FROM authorizations z WHERE z.project_id = p.id AND z.revoked_at IS NULL AND $today BETWEEN z.valid_from AND z.valid_until)
                FROM projects p {where}
                ORDER BY p.status, p.updated_at DESC
                """).With("$today", DbValues.Date(clock.Today));
            return await cmd.ReadAllAsync(r => new ProjectSummary(Map(r), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10), r.IsDBNull(11) ? null : DbValues.ParseDate(r.GetString(11)), r.GetInt64(12) > 0), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<Project?> GetAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"SELECT {Columns} FROM projects p WHERE p.id = $id").With("$id", projectId);
            var list = await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false);
            return list.FirstOrDefault();
        }, cancellationToken);

    public Task CreateAsync(Project project, AssessmentAuthorization authorization, Asset? firstAsset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(authorization);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command(
                "INSERT INTO projects (id, workspace_id, name, asset_owner, purpose, status, created_by, created_at, updated_at) SELECT $id, w.id, $n, $o, $p, 'active', $u, $t, $t FROM workspaces w", tx)
                .With("$id", project.Id).With("$n", project.Name).With("$o", project.AssetOwner).With("$p", project.Purpose).With("$u", db.OperatorUserId).With("$t", DbValues.Time(project.CreatedAt)))
            {
                await ExecuteUniqueAsync(cmd, "The project name is already used in this workspace.", cancellationToken).ConfigureAwait(false);
            }
            await AuthorizationRepository.InsertAsync(c, tx, authorization, db.OperatorUserId, cancellationToken).ConfigureAwait(false);
            await db.AuditAsync(c, tx, clock, "project.created", "project", project.Id, project.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
            await db.AuditAsync(c, tx, clock, "authorization.recorded", "authorization", authorization.Id, project.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (firstAsset is not null)
            {
                await AssetRepository.InsertAsync(c, tx, firstAsset, cancellationToken).ConfigureAwait(false);
                await db.AuditAsync(c, tx, clock, "asset.registered", "asset", firstAsset.Id, project.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);
    }

    public Task UpdateAsync(Project project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("UPDATE projects SET name = $n, asset_owner = $o, purpose = $p, status = $s, updated_at = $u, archived_at = $a WHERE id = $id", tx)
                .With("$n", project.Name).With("$o", project.AssetOwner).With("$p", project.Purpose).With("$s", DbValues.Enum(project.Status))
                .With("$u", DbValues.Time(project.UpdatedAt)).With("$a", project.ArchivedAt is { } a ? DbValues.Time(a) : null).With("$id", project.Id))
            {
                await ExecuteUniqueAsync(cmd, "The project name is already used in this workspace.", cancellationToken).ConfigureAwait(false);
            }
            await db.AuditAsync(c, tx, clock, project.IsArchived ? "project.archived" : "project.updated", "project", project.Id, project.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task ReactivateAsync(Project project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        return db.WriteAsync(async (c, tx) =>
        {
            await using var cmd = c.Command("UPDATE projects SET status = $s, updated_at = $u, archived_at = NULL WHERE id = $id", tx)
                .With("$s", DbValues.Enum(project.Status)).With("$u", DbValues.Time(project.UpdatedAt)).With("$id", project.Id);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await db.AuditAsync(c, tx, clock, "project.reactivated", "project", project.Id, project.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    // ------------------------------------------------------------------ penghapusan permanen proyek

    public Task<ProjectDeletionPreview> PreviewDeletionAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(c => PreviewAsync(c, null, projectId, cancellationToken), cancellationToken);

    private static async Task<ProjectDeletionPreview> PreviewAsync(SqliteConnection c, SqliteTransaction? tx, string projectId, CancellationToken cancellationToken)
    {
        await using var head = c.Command("""
            SELECT p.name,
              (SELECT count(*) FROM assessments WHERE project_id = p.id),
              (SELECT count(*) FROM findings WHERE project_id = p.id),
              (SELECT count(*) FROM assessment_sources s JOIN assessments a ON a.id = s.assessment_id WHERE a.project_id = p.id),
              (SELECT count(*) FROM scan_runs WHERE project_id = p.id)
            FROM projects p WHERE p.id = $p
            """, tx).With("$p", projectId);
        var rows = await head.ReadAllAsync(r => (Name: r.GetString(0), Assessments: r.GetInt32(1), Findings: r.GetInt32(2), Sources: r.GetInt32(3), Scans: r.GetInt32(4)), cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            throw new NotFoundException("Project not found.");
        }
        var row = rows[0];
        return new ProjectDeletionPreview(projectId, row.Name, row.Assessments, row.Findings, row.Sources, row.Scans);
    }

    public Task<ProjectDeletionResult> DeleteAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            var preview = await PreviewAsync(c, tx, projectId, cancellationToken).ConfigureAwait(false);
            var storedPaths = await ReadStringsAsync(c, tx,
                "SELECT DISTINCT s.stored_path FROM assessment_sources s JOIN assessments a ON a.id = s.assessment_id WHERE a.project_id = $p", projectId, cancellationToken).ConfigureAwait(false);
            var scanIds = await ReadStringsAsync(c, tx, "SELECT id FROM scan_runs WHERE project_id = $p", projectId, cancellationToken).ConfigureAwait(false);
            await ExecAsync(c, tx, "UPDATE purge_guard SET allow_purge = 1 WHERE singleton = 1", null, cancellationToken).ConfigureAwait(false);
            await ExecAsync(c, tx, "DELETE FROM projects WHERE id = $p", projectId, cancellationToken).ConfigureAwait(false);
            await ExecAsync(c, tx, "UPDATE purge_guard SET allow_purge = 0 WHERE singleton = 1", null, cancellationToken).ConfigureAwait(false);
            var stillUsed = await ReadStringsAsync(c, tx, "SELECT DISTINCT stored_path FROM assessment_sources", null, cancellationToken).ConfigureAwait(false);
            // audit_logs tidak memiliki FK ke projects dan tidak ikut cascade, sehingga jejak audit (termasuk baris ini) tetap ada.
            var details = System.Text.Json.JsonSerializer.Serialize(new { name = preview.Name, assessments = preview.AssessmentCount, findings = preview.FindingCount, sources = preview.SourceCount, scan_runs = preview.ScanRunCount });
            await db.AuditAsync(c, tx, clock, "project.deleted", "project", projectId, projectId, details, cancellationToken).ConfigureAwait(false);
            var unreferenced = storedPaths.Except(stillUsed, StringComparer.Ordinal).ToList();
            return new ProjectDeletionResult(preview, unreferenced, scanIds.Select(id => $"scans/{id}").ToList());
        }, cancellationToken);

    private static async Task<List<string>> ReadStringsAsync(SqliteConnection c, SqliteTransaction tx, string sql, string? projectId, CancellationToken cancellationToken)
    {
        await using var cmd = c.Command(sql, tx);
        if (projectId is not null)
        {
            cmd.With("$p", projectId);
        }
        return [.. await cmd.ReadAllAsync(r => r.GetString(0), cancellationToken).ConfigureAwait(false)];
    }

    private static async Task ExecAsync(SqliteConnection c, SqliteTransaction tx, string sql, string? projectId, CancellationToken cancellationToken)
    {
        await using var cmd = c.Command(sql, tx);
        if (projectId is not null)
        {
            cmd.With("$p", projectId);
        }
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task ExecuteUniqueAsync(SqliteCommand cmd, string duplicateMessage, CancellationToken cancellationToken)
    {
        try
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19 && ex.Message.Contains("UNIQUE", StringComparison.Ordinal))
        {
            throw new Domain.DomainRuleException(duplicateMessage);
        }
    }

    private static Project Map(SqliteDataReader r) => Project.Restore(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3), DbValues.ParseEnum<ProjectStatus>(r.GetString(4)),
        DbValues.ParseTime(r.GetString(5)), DbValues.ParseTime(r.GetString(6)), r.IsDBNull(7) ? null : DbValues.ParseTime(r.GetString(7)));
}
