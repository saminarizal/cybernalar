using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CyberNalar.Application.Persistence;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence;

/// <summary>Satu migrasi SQL dari db/migrations (resource tersemat).</summary>
public sealed record Migration(int Version, string Name, string Sql)
{
    /// <summary>Direktif baris pertama: foreign key dimatikan selama migrasi yang membangun ulang tabel.</summary>
    public const string ForeignKeysOffDirective = "-- cybernalar:foreign_keys=off";

    public string Checksum => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sql)));

    public bool RequiresForeignKeysOff => Sql.StartsWith(ForeignKeysOffDirective, StringComparison.Ordinal);
}

/// <summary>
/// Menerapkan migrasi berurutan dalam transaksi dan mencatat checksum. Menolak membuka basis data bila
/// checksum migrasi yang sudah diterapkan berbeda (berkas migrasi tidak boleh diubah setelah rilis).
/// </summary>
public static class MigrationRunner
{
    public static IReadOnlyList<Migration> Embedded { get; } = LoadEmbedded();

    public static async Task<IReadOnlyList<Migration>> PendingAsync(SqliteConnection connection, CancellationToken cancellationToken = default)
    {
        var applied = await AppliedAsync(connection, cancellationToken).ConfigureAwait(false);
        foreach (var m in applied)
        {
            var known = Embedded.FirstOrDefault(e => e.Version == m.Version)
                ?? throw new InvalidDataException($"The database uses migration {m.Version}, which this version of the app does not recognize. Update the app.");
            if (known.Checksum != m.Checksum)
            {
                throw new InvalidDataException($"The checksum of migration {m.Version} ({m.Name}) does not match. The database or migration file has been modified.");
            }
        }
        var versions = applied.Select(a => a.Version).ToHashSet();
        return Embedded.Where(e => !versions.Contains(e.Version)).ToList();
    }

    public static async Task<int> ApplyPendingAsync(SqliteConnection connection, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var pending = await PendingAsync(connection, cancellationToken).ConfigureAwait(false);
        foreach (var migration in pending)
        {
            await ApplyAsync(connection, migration, now, cancellationToken).ConfigureAwait(false);
        }
        return pending.Count;
    }

    /// <summary>
    /// Satu migrasi dalam satu transaksi. Untuk migrasi berdirektif <see cref="Migration.ForeignKeysOffDirective"/>,
    /// PRAGMA foreign_keys dimatikan sebelum transaksi (tidak berlaku di dalam transaksi), PRAGMA foreign_key_check
    /// harus kosong sebelum COMMIT, lalu foreign key dinyalakan kembali apa pun hasilnya (prosedur SQLite 12 langkah).
    /// </summary>
    private static async Task ApplyAsync(SqliteConnection connection, Migration migration, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (migration.RequiresForeignKeysOff)
        {
            await SetForeignKeysAsync(connection, enabled: false, cancellationToken).ConfigureAwait(false);
        }
        try
        {
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (var cmd = connection.Command(migration.Sql, tx))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            if (migration.RequiresForeignKeysOff)
            {
                await using var check = connection.Command("SELECT count(*) FROM pragma_foreign_key_check", tx);
                var violations = await check.ScalarLongAsync(cancellationToken).ConfigureAwait(false);
                if (violations > 0)
                {
                    throw new InvalidDataException($"Migration {migration.Version} ({migration.Name}) left {violations} foreign key violations; rolled back.");
                }
            }
            await using (var record = connection.Command("INSERT INTO schema_migrations (version, name, checksum, applied_at) VALUES ($v, $n, $c, $t)", tx)
                .With("$v", migration.Version).With("$n", migration.Name).With("$c", migration.Checksum).With("$t", DbValues.Time(now)))
            {
                await record.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (migration.RequiresForeignKeysOff)
            {
                await SetForeignKeysAsync(connection, enabled: true, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task SetForeignKeysAsync(SqliteConnection connection, bool enabled, CancellationToken cancellationToken)
    {
        await using var cmd = connection.Command(enabled ? "PRAGMA foreign_keys = ON" : "PRAGMA foreign_keys = OFF");
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<IReadOnlyList<MigrationInfo>> AppliedAsync(SqliteConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var exists = connection.Command("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_migrations'");
        if (await exists.ScalarLongAsync(cancellationToken).ConfigureAwait(false) == 0)
        {
            return [];
        }
        await using var cmd = connection.Command("SELECT version, name, checksum, applied_at FROM schema_migrations ORDER BY version");
        return await cmd.ReadAllAsync(r => new MigrationInfo(r.GetInt32(0), r.GetString(1), r.GetString(2), DbValues.ParseTime(r.GetString(3))), cancellationToken).ConfigureAwait(false);
    }

    private static List<Migration> LoadEmbedded()
    {
        var asm = typeof(MigrationRunner).Assembly;
        var list = new List<Migration>();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("Migrations.", StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal)))
        {
            var file = name["Migrations.".Length..];
            if (!int.TryParse(file.AsSpan(0, 4), out var version))
            {
                throw new InvalidDataException($"Invalid migration name: {file}");
            }
            using var stream = asm.GetManifestResourceStream(name) ?? throw new InvalidDataException(name);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            list.Add(new Migration(version, file, reader.ReadToEnd()));
        }
        return list.OrderBy(m => m.Version).ToList();
    }
}
