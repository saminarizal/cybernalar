using System.Text;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Findings;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

public sealed class EvidenceRepository(WorkspaceDatabase db, IClock clock) : IEvidenceRepository
{
    private const string Select = "SELECT e.id, e.finding_id, f.title, e.evidence_type, e.origin, e.summary, e.stored_path, e.sha256, e.size_bytes, e.media_type, e.is_sensitive, e.integrity_status, e.created_at FROM finding_evidence e JOIN findings f ON f.id = e.finding_id";

    public Task<IReadOnlyList<EvidenceItem>> ListAsync(EvidenceQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return db.ReadAsync<IReadOnlyList<EvidenceItem>>(async c =>
        {
            var where = new StringBuilder(" WHERE 1 = 1");
            await using var cmd = c.CreateCommand();
            if (query.ProjectId is not null)
            {
                where.Append(" AND f.project_id = $p");
                cmd.With("$p", query.ProjectId);
            }
            if (query.FindingId is not null)
            {
                where.Append(" AND e.finding_id = $f");
                cmd.With("$f", query.FindingId);
            }
            if (query.Type is { } type)
            {
                where.Append(" AND e.evidence_type = $t");
                cmd.With("$t", DbValues.Enum(type));
            }
            if (query.OnlyIntegrityFailed)
            {
                where.Append(" AND e.integrity_status = 'failed'");
            }
            cmd.CommandText = $"{Select}{where} ORDER BY e.created_at DESC LIMIT 500";
            return await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<EvidenceItem?> GetAsync(string evidenceId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"{Select} WHERE e.id = $id").With("$id", evidenceId);
            return (await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        }, cancellationToken);

    public Task AddAsync(NewEvidence evidence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        return db.WriteAsync(async (c, tx) =>
        {
            var id = Guid.CreateVersion7().ToString();
            await using (var cmd = c.Command("""
                INSERT INTO finding_evidence (id, finding_id, evidence_type, origin, stored_path, sha256, size_bytes, media_type, summary, is_sensitive, integrity_status, integrity_checked_at, created_by, created_at)
                VALUES ($id, $f, $t, 'analyst', $p, $s, $sz, $m, $sum, $sen, $int, $chk, $u, $at)
                """, tx)
                .With("$id", id).With("$f", evidence.FindingId).With("$t", DbValues.Enum(evidence.Type)).With("$p", evidence.StoredPath).With("$s", evidence.Sha256)
                .With("$sz", evidence.SizeBytes).With("$m", evidence.MediaType).With("$sum", evidence.Summary).With("$sen", evidence.IsSensitive ? 1 : 0)
                .With("$int", evidence.Sha256 is null ? "unverified" : "verified").With("$chk", evidence.Sha256 is null ? null : DbValues.Time(clock.UtcNow))
                .With("$u", db.OperatorUserId).With("$at", DbValues.Time(clock.UtcNow)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await using var project = c.Command("SELECT project_id FROM findings WHERE id = $f", tx).With("$f", evidence.FindingId);
            var projectId = (string?)await project.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            await db.AuditAsync(c, tx, clock, "evidence.added", "finding_evidence", id, projectId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task SetIntegrityAsync(string evidenceId, IntegrityStatus status, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("UPDATE finding_evidence SET integrity_status = $s, integrity_checked_at = $t WHERE id = $id", tx)
                .With("$s", DbValues.Enum(status)).With("$t", DbValues.Time(clock.UtcNow)).With("$id", evidenceId))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await db.AuditAsync(c, tx, clock, "evidence.integrity_checked", "finding_evidence", evidenceId, null, $"{{\"status\":\"{DbValues.Enum(status)}\"}}", cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    private static EvidenceItem Map(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), DbValues.ParseEnum<EvidenceType>(r.GetString(3)), DbValues.ParseEnum<EvidenceOrigin>(r.GetString(4)),
        r.GetNullableString(5), r.GetNullableString(6), r.GetNullableString(7), r.GetNullableInt64(8), r.GetNullableString(9), r.GetInt64(10) == 1,
        DbValues.ParseEnum<IntegrityStatus>(r.GetString(11)), DbValues.ParseTime(r.GetString(12)));
}
