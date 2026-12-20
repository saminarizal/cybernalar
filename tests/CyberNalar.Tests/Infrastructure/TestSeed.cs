using CyberNalar.Domain.Findings;
using CyberNalar.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Data uji yang ditulis langsung ke basis data. Importer belum ada, jadi temuan untuk uji kueri
/// dan bukti disisipkan di sini — hanya di proyek uji, tidak pernah oleh aplikasi.
/// </summary>
internal static class TestSeed
{
    public static async Task<string> InsertFindingAsync(TestWorkspace ws, string projectId, string assessmentId, string key, string title, Severity severity, string location)
    {
        await using var c = await ws.OpenRawAsync();
        var id = Guid.CreateVersion7().ToString();
        var now = DbValues.Time(DateTimeOffset.UtcNow);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO findings (id, project_id, first_assessment_id, display_key, fingerprint, finding_type, title, description, primary_location, reported_severity, first_seen_at, last_seen_at)
            VALUES ($id, $p, $a, $k, $fp, 'code', $t, 'Deskripsi uji', $l, $s, $now, $now)
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$p", projectId);
        cmd.Parameters.AddWithValue("$a", assessmentId);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$fp", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key))));
        cmd.Parameters.AddWithValue("$t", title);
        cmd.Parameters.AddWithValue("$l", location);
        cmd.Parameters.AddWithValue("$s", DbValues.Enum(severity));
        cmd.Parameters.AddWithValue("$now", now);
        await cmd.ExecuteNonQueryAsync();
        return id;
    }

    public static async Task ExecuteAsync(TestWorkspace ws, string sql)
    {
        await using var c = await ws.OpenRawAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<long> ScalarAsync(TestWorkspace ws, string sql)
    {
        await using var c = await ws.OpenRawAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
