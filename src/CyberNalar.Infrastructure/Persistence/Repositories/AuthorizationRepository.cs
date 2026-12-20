using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Authorizations;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

public sealed class AuthorizationRepository(WorkspaceDatabase db, IClock clock) : IAuthorizationRepository
{
    private const string Select = "SELECT a.id, a.project_id, a.grantor, a.document_path, a.document_sha256, a.valid_from, a.valid_until, a.recorded_at, a.revoked_at, (SELECT group_concat(assessment_type) FROM authorization_assessment_types t WHERE t.authorization_id = a.id) FROM authorizations a";

    public Task<IReadOnlyList<AssessmentAuthorization>> ListByProjectAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<AssessmentAuthorization>>(async c =>
        {
            await using var cmd = c.Command($"{Select} WHERE a.project_id = $p ORDER BY a.valid_until DESC").With("$p", projectId);
            return await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<AssessmentAuthorization?> GetAsync(string authorizationId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"{Select} WHERE a.id = $id").With("$id", authorizationId);
            return (await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        }, cancellationToken);

    public Task AddAsync(AssessmentAuthorization authorization, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        return db.WriteAsync(async (c, tx) =>
        {
            await InsertAsync(c, tx, authorization, db.OperatorUserId, cancellationToken).ConfigureAwait(false);
            await db.AuditAsync(c, tx, clock, "authorization.recorded", "authorization", authorization.Id, authorization.ProjectId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task RevokeAsync(AssessmentAuthorization authorization, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("UPDATE authorizations SET revoked_at = $r WHERE id = $id", tx).With("$r", DbValues.Time(authorization.RevokedAt!.Value)).With("$id", authorization.Id))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await db.AuditAsync(c, tx, clock, "authorization.revoked", "authorization", authorization.Id, authorization.ProjectId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    internal static async Task InsertAsync(SqliteConnection c, SqliteTransaction tx, AssessmentAuthorization a, string userId, CancellationToken cancellationToken)
    {
        await using (var cmd = c.Command(
            "INSERT INTO authorizations (id, project_id, grantor, document_path, document_sha256, valid_from, valid_until, recorded_by, recorded_at) VALUES ($id, $p, $g, $dp, $ds, $f, $u, $by, $at)", tx)
            .With("$id", a.Id).With("$p", a.ProjectId).With("$g", a.Grantor).With("$dp", a.DocumentPath).With("$ds", a.DocumentSha256)
            .With("$f", DbValues.Date(a.ValidFrom)).With("$u", DbValues.Date(a.ValidUntil)).With("$by", userId).With("$at", DbValues.Time(a.RecordedAt)))
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        foreach (var type in a.AssessmentTypes)
        {
            await using var t = c.Command("INSERT INTO authorization_assessment_types (authorization_id, assessment_type) VALUES ($id, $t)", tx).With("$id", a.Id).With("$t", DbValues.Enum(type));
            await t.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static AssessmentAuthorization Map(SqliteDataReader r)
    {
        var types = (r.GetNullableString(9) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(DbValues.ParseEnum<AssessmentType>);
        return AssessmentAuthorization.Restore(r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3), r.GetNullableString(4),
            DbValues.ParseDate(r.GetString(5)), DbValues.ParseDate(r.GetString(6)), types, DbValues.ParseTime(r.GetString(7)), r.IsDBNull(8) ? null : DbValues.ParseTime(r.GetString(8)));
    }
}
