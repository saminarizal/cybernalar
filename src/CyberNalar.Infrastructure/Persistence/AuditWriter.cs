using CyberNalar.Domain.Audit;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence;

/// <summary>Menulis dan membaca log audit berantai hash (tabel audit_logs, append-only).</summary>
internal static class AuditWriter
{
    public static async Task AppendAsync(SqliteConnection connection, SqliteTransaction tx, DateTimeOffset occurredAt, string? actorUserId, string action, string objectType, string objectId, string? projectId, string detailsJson, CancellationToken cancellationToken)
    {
        await using var last = connection.Command("SELECT entry_hash FROM audit_logs ORDER BY seq DESC LIMIT 1", tx);
        var prev = (string?)await last.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? AuditChain.GenesisHash;
        var record = new AuditRecord(Guid.CreateVersion7().ToString(), TruncateToMilliseconds(occurredAt), actorUserId, action, objectType, objectId, projectId, detailsJson);
        var hash = AuditChain.ComputeHash(prev, record);
        await using var insert = connection.Command(
            "INSERT INTO audit_logs (id, occurred_at, actor_user_id, action, object_type, object_id, project_id, details_json, prev_hash, entry_hash) VALUES ($id, $at, $actor, $action, $type, $obj, $project, $details, $prev, $hash)", tx)
            .With("$id", record.Id).With("$at", DbValues.Time(record.OccurredAt)).With("$actor", actorUserId).With("$action", action).With("$type", objectType)
            .With("$obj", objectId).With("$project", projectId).With("$details", detailsJson).With("$prev", prev).With("$hash", hash);
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<List<(long Seq, AuditRecord Record, string Prev, string Hash)>> ReadAllAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var cmd = connection.Command("SELECT seq, id, occurred_at, actor_user_id, action, object_type, object_id, project_id, details_json, prev_hash, entry_hash FROM audit_logs ORDER BY seq");
        return await cmd.ReadAllAsync(r => (r.GetInt64(0), new AuditRecord(r.GetString(1), DbValues.ParseTime(r.GetString(2)), r.GetNullableString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetNullableString(7), r.GetString(8)), r.GetString(9), r.GetString(10)), cancellationToken).ConfigureAwait(false);
    }

    private static DateTimeOffset TruncateToMilliseconds(DateTimeOffset value) =>
        new(value.UtcDateTime.Ticks - (value.UtcDateTime.Ticks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);
}
