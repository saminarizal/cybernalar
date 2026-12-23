using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain.Audit;
using CyberNalar.Infrastructure.Paths;
using CyberNalar.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace CyberNalar.Infrastructure.Maintenance;

/// <summary>Info basis data, cadangan (opsional terenkripsi), pemulihan tervalidasi, dan verifikasi rantai audit.</summary>
public sealed partial class DatabaseMaintenance(WorkspaceDatabase db, IWorkspaceManager workspaces, IClock clock, ILogger<DatabaseMaintenance> logger) : IDatabaseMaintenance
{
    private const string PlainExtension = ".db";
    private const string EncryptedExtension = ".cnbak";

    public Task<DatabaseInfo> GetInfoAsync(CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            var migrations = await MigrationRunner.AppliedAsync(c, cancellationToken).ConfigureAwait(false);
            await using var integrity = c.Command("PRAGMA integrity_check");
            var ok = (string?)await integrity.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) == "ok";
            await using var version = c.Command("SELECT sqlite_version()");
            var sqlite = (string?)await version.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "?";
            var path = db.Layout.DatabasePath;
            return new DatabaseInfo(path, new FileInfo(path).Length, migrations.Count == 0 ? 0 : migrations.Max(m => m.Version), migrations, ok, sqlite);
        }, cancellationToken);

    public async Task<BackupInfo> CreateBackupAsync(string? passphrase, CancellationToken cancellationToken = default)
    {
        var layout = db.Layout;
        AppPaths.CreatePrivateDirectory(layout.BackupsDirectory);
        var stamp = clock.UtcNow.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
        var plain = Path.Combine(layout.BackupsDirectory, $"cybernalar-{stamp}{PlainExtension}");
        await using (var source = await db.OpenAsync(cancellationToken).ConfigureAwait(false))
        await using (var target = await WorkspaceDatabase.OpenAsync(plain, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            source.BackupDatabase(target);
        }
        SqliteConnection.ClearAllPools();
        var final = plain;
        if (!string.IsNullOrEmpty(passphrase))
        {
            final = Path.ChangeExtension(plain, EncryptedExtension);
            await BackupCrypto.EncryptAsync(plain, final, passphrase, cancellationToken).ConfigureAwait(false);
            File.Delete(plain);
        }
        await db.WriteAsync((c, tx) => db.AuditAsync(c, tx, clock, "database.backup_created", "workspace", workspaces.Current?.Id ?? "-", null,
            $"{{\"file\":\"{Path.GetFileName(final)}\",\"encrypted\":{(final.EndsWith(EncryptedExtension, StringComparison.Ordinal) ? "true" : "false")}}}", cancellationToken), cancellationToken).ConfigureAwait(false);
        LogBackup(final);
        return Describe(final);
    }

    public Task<IReadOnlyList<BackupInfo>> ListBackupsAsync(CancellationToken cancellationToken = default)
    {
        var dir = db.Layout.BackupsDirectory;
        IReadOnlyList<BackupInfo> list = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir).Where(f => f.EndsWith(PlainExtension, StringComparison.Ordinal) || f.EndsWith(EncryptedExtension, StringComparison.Ordinal))
                .Select(Describe).OrderByDescending(b => b.CreatedAt).ToList()
            : [];
        return Task.FromResult(list);
    }

    public async Task RestoreAsync(string backupPath, string? passphrase, CancellationToken cancellationToken = default)
    {
        var profile = workspaces.Current ?? throw new InvalidOperationException("Open a workspace before restoring a backup.");
        var layout = db.Layout;
        AppPaths.CreatePrivateDirectory(layout.TempDirectory);
        var candidate = Path.Combine(layout.TempDirectory, $"restore-{Guid.NewGuid():N}.db");
        try
        {
            if (BackupCrypto.IsEncrypted(backupPath))
            {
                if (string.IsNullOrEmpty(passphrase))
                {
                    throw new InvalidDataException("This backup is encrypted; enter its passphrase.");
                }
                await BackupCrypto.DecryptAsync(backupPath, candidate, passphrase, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                File.Copy(backupPath, candidate);
            }
            await ValidateCandidateAsync(candidate, profile.Id, cancellationToken).ConfigureAwait(false);

            workspaces.Close();
            SqliteConnection.ClearAllPools();
            var preRestore = Path.Combine(layout.BackupsDirectory, $"pre-restore-{clock.UtcNow:yyyyMMdd-HHmmss}{PlainExtension}");
            File.Copy(layout.DatabasePath, preRestore);
            foreach (var sidecar in new[] { "-wal", "-shm" })
            {
                var f = layout.DatabasePath + sidecar;
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
            File.Copy(candidate, layout.DatabasePath, overwrite: true);
            await workspaces.OpenAsync(layout.RootPath, cancellationToken).ConfigureAwait(false);
            await db.WriteAsync((c, tx) => db.AuditAsync(c, tx, clock, "database.restored", "workspace", profile.Id, null,
                $"{{\"file\":\"{Path.GetFileName(backupPath)}\",\"pre_restore\":\"{Path.GetFileName(preRestore)}\"}}", cancellationToken), cancellationToken).ConfigureAwait(false);
            LogRestored(backupPath);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }

    public Task<AuditVerification> VerifyAuditChainAsync(CancellationToken cancellationToken = default) =>
        db.ReadAsync(c => VerifyAsync(c, cancellationToken), cancellationToken);

    private static async Task<AuditVerification> VerifyAsync(SqliteConnection c, CancellationToken cancellationToken)
    {
        var rows = await AuditWriter.ReadAllAsync(c, cancellationToken).ConfigureAwait(false);
        var broken = AuditChain.FindFirstBreak(rows.Select(r => (r.Record, r.Prev, r.Hash)).ToList());
        return new AuditVerification(rows.Count, broken is null, broken is { } i ? rows[i].Seq : null);
    }

    /// <summary>Cadangan hanya dipulihkan bila utuh, migrasinya dikenal, milik workspace yang sama, dan rantai auditnya utuh.</summary>
    private static async Task ValidateCandidateAsync(string candidate, string workspaceId, CancellationToken cancellationToken)
    {
        await using var c = await WorkspaceDatabase.OpenAsync(candidate, SqliteOpenMode.ReadWrite, cancellationToken).ConfigureAwait(false);
        await using (var integrity = c.Command("PRAGMA integrity_check"))
        {
            if ((string?)await integrity.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) != "ok")
            {
                throw new InvalidDataException("The backup failed the SQLite integrity check.");
            }
        }
        _ = await MigrationRunner.PendingAsync(c, cancellationToken).ConfigureAwait(false);
        await using (var ws = c.Command("SELECT id FROM workspaces LIMIT 1"))
        {
            if ((string?)await ws.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) != workspaceId)
            {
                throw new InvalidDataException("This backup belongs to another workspace.");
            }
        }
        var audit = await VerifyAsync(c, cancellationToken).ConfigureAwait(false);
        if (!audit.IsIntact)
        {
            throw new InvalidDataException($"The audit chain in the backup is broken from entry {audit.FirstBrokenSeq}.");
        }
    }

    private static BackupInfo Describe(string path)
    {
        var info = new FileInfo(path);
        return new BackupInfo(path, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), info.Length, path.EndsWith(EncryptedExtension, StringComparison.Ordinal));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Backup created: {Path}")]
    private partial void LogBackup(string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database restored from {Path}")]
    private partial void LogRestored(string path);
}
