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
