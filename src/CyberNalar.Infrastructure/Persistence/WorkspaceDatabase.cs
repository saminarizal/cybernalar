using CyberNalar.Application.Abstractions;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence;

/// <summary>Struktur folder satu workspace.</summary>
public sealed record WorkspaceLayout(string RootPath)
{
    public const string DatabaseFileName = "workspace.db";

    public string DatabasePath => Path.Combine(RootPath, DatabaseFileName);
    public string BackupsDirectory => Path.Combine(RootPath, "backups");
    public string FilesDirectory => Path.Combine(RootPath, "files");
    public string TempDirectory => Path.Combine(RootPath, "tmp");

    public string Resolve(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(RootPath, relativePath));
        var root = Path.GetFullPath(RootPath) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.Ordinal) ? full : throw new UnauthorizedAccessException("The path is outside the workspace.");
    }
}

/// <summary>
/// Pemilik koneksi SQLite untuk workspace aktif. Hanya proses .NET yang menulis (ADR-0012).
/// Setiap koneksi menyalakan foreign_keys, WAL, dan busy_timeout sesuai kontrak migrasi.
/// </summary>
public sealed class WorkspaceDatabase
{
    private WorkspaceLayout? _layout;

    public WorkspaceLayout Layout => _layout ?? throw new InvalidOperationException("No workspace is open yet.");

    public bool IsOpen => _layout is not null;

    /// <summary>Pengguna (operator) aktif; diisi saat workspace dibuka.</summary>
    public string OperatorUserId { get; internal set; } = string.Empty;

    internal void Attach(WorkspaceLayout layout) => _layout = layout;

    internal void Detach()
    {
        if (_layout is not null)
        {
            SqliteConnection.ClearAllPools();
        }
        _layout = null;
        OperatorUserId = string.Empty;
    }

    public Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default) => OpenAsync(Layout.DatabasePath, cancellationToken: cancellationToken);

    public static async Task<SqliteConnection> OpenAsync(string databasePath, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate, CancellationToken cancellationToken = default)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = mode, ForeignKeys = true, Pooling = true };
        var connection = new SqliteConnection(builder.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var pragma = connection.Command("PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;");
            await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            // DEF-QA-10: berkas rusak gagal di PRAGMA pertama; koneksi harus ditutup (bukan dikembalikan ke pool)
            // agar Windows tidak mengunci berkas yang perlu disalin atau dipulihkan pengguna.
            SqliteConnection.ClearPool(connection);
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Menjalankan satu unit kerja dalam transaksi; audit ditulis di transaksi yang sama.</summary>
    public async Task<T> WriteAsync<T>(Func<SqliteConnection, SqliteTransaction, Task<T>> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var result = await work(connection, tx).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    public Task WriteAsync(Func<SqliteConnection, SqliteTransaction, Task> work, CancellationToken cancellationToken = default) =>
        WriteAsync<bool>(async (c, t) => { await work(c, t).ConfigureAwait(false); return true; }, cancellationToken);

    public async Task<T> ReadAsync<T>(Func<SqliteConnection, Task<T>> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        return await work(connection).ConfigureAwait(false);
    }

    /// <summary>Menulis entri audit berantai hash di transaksi yang sedang berjalan.</summary>
    public Task AuditAsync(SqliteConnection connection, SqliteTransaction tx, IClock clock, string action, string objectType, string objectId, string? projectId, string detailsJson = "{}", CancellationToken cancellationToken = default) =>
        AuditWriter.AppendAsync(connection, tx, clock.UtcNow, OperatorUserId.Length == 0 ? null : OperatorUserId, action, objectType, objectId, projectId, detailsJson, cancellationToken);
}
