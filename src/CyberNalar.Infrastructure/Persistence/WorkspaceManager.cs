using System.Security.Cryptography;
using System.Text;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain.Workspaces;
using CyberNalar.Infrastructure.Paths;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace CyberNalar.Infrastructure.Persistence;

/// <summary>Membuat dan membuka workspace: folder privat, satu berkas SQLite, migrasi, dan operator lokal.</summary>
public sealed partial class WorkspaceManager(WorkspaceDatabase database, IClock clock, ILogger<WorkspaceManager> logger) : IWorkspaceManager
{
    public WorkspaceProfile? Current { get; private set; }

    public event EventHandler? CurrentChanged;

    public bool Exists(string rootPath) => !string.IsNullOrWhiteSpace(rootPath) && File.Exists(new WorkspaceLayout(rootPath).DatabasePath);

    public async Task<WorkspaceProfile> CreateAsync(string name, string rootPath, bool offlineMode, int? retentionDays, CancellationToken cancellationToken = default)
    {
        var profile = WorkspaceProfile.Create(name, rootPath, offlineMode, retentionDays);
        var layout = new WorkspaceLayout(profile.RootPath);
        foreach (var dir in new[] { layout.RootPath, layout.BackupsDirectory, layout.FilesDirectory, layout.TempDirectory })
        {
            AppPaths.CreatePrivateDirectory(dir);
        }
        await using (var connection = await WorkspaceDatabase.OpenAsync(layout.DatabasePath, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            await MigrationRunner.ApplyPendingAsync(connection, clock.UtcNow, cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var userId = await EnsureOperatorAsync(connection, tx, cancellationToken).ConfigureAwait(false);
            await using (var insert = connection.Command(
                "INSERT INTO workspaces (id, name, root_path, offline_mode, retention_days, created_by, created_at) VALUES ($id, $n, $p, $o, $r, $u, $t)", tx)
                .With("$id", profile.Id).With("$n", profile.Name).With("$p", profile.RootPath).With("$o", profile.OfflineMode ? 1 : 0)
                .With("$r", profile.RetentionDays).With("$u", userId).With("$t", DbValues.Time(clock.UtcNow)))
            {
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await AuditWriter.AppendAsync(connection, tx, clock.UtcNow, userId, "workspace.created", "workspace", profile.Id, null, "{}", cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        LogCreated(profile.RootPath);
        return await OpenAsync(profile.RootPath, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WorkspaceProfile> OpenAsync(string rootPath, CancellationToken cancellationToken = default)
    {
        var layout = new WorkspaceLayout(Path.GetFullPath(rootPath));
        if (!File.Exists(layout.DatabasePath))
        {
            throw new FileNotFoundException("Workspace database not found.", layout.DatabasePath);
        }
        Close();
        await using var connection = await WorkspaceDatabase.OpenAsync(layout.DatabasePath, SqliteOpenMode.ReadWrite, cancellationToken).ConfigureAwait(false);
        try
        {
            return await OpenCoreAsync(connection, layout, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            SqliteConnection.ClearPool(connection); // DEF-QA-10: jangan biarkan pool memegang berkas yang gagal dibuka
            throw;
        }
    }

    private async Task<WorkspaceProfile> OpenCoreAsync(SqliteConnection connection, WorkspaceLayout layout, CancellationToken cancellationToken)
    {
        var pending = await MigrationRunner.PendingAsync(connection, cancellationToken).ConfigureAwait(false);
        if (pending.Count > 0)
        {
            await BackupBeforeMigrationAsync(connection, layout, cancellationToken).ConfigureAwait(false);
            await MigrationRunner.ApplyPendingAsync(connection, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        }
        string userId;
        await using (var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            userId = await EnsureOperatorAsync(connection, tx, cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        await using var cmd = connection.Command("SELECT id, name, offline_mode, retention_days FROM workspaces LIMIT 1");
        var rows = await cmd.ReadAllAsync(r => (Id: r.GetString(0), Name: r.GetString(1), Offline: r.GetInt64(2) == 1, Retention: r.GetNullableInt64(3)), cancellationToken).ConfigureAwait(false);
        var row = rows.Count == 1 ? rows[0] : throw new InvalidDataException("The database does not contain workspace data.");
        // root_path dari folder yang dibuka, bukan dari basis data, agar workspace dapat dipindah.
        var profile = WorkspaceProfile.Restore(row.Id, row.Name, layout.RootPath, row.Offline, row.Retention is null ? null : (int)row.Retention);
        database.Attach(layout);
        database.OperatorUserId = userId;
        Current = profile;
        LogOpened(layout.RootPath);
        CurrentChanged?.Invoke(this, EventArgs.Empty);
        return profile;
    }

    public async Task UpdateAsync(WorkspaceProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await database.WriteAsync(async (c, tx) =>
        {
            await using var cmd = c.Command("UPDATE workspaces SET name = $n, offline_mode = $o, retention_days = $r WHERE id = $id", tx)
                .With("$n", profile.Name).With("$o", profile.OfflineMode ? 1 : 0).With("$r", profile.RetentionDays).With("$id", profile.Id);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await database.AuditAsync(c, tx, clock, "workspace.updated", "workspace", profile.Id, null, $"{{\"offline_mode\":{(profile.OfflineMode ? "true" : "false")}}}", cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        Current = profile;
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Close()
    {
        if (Current is null)
        {
            return;
        }
        database.Detach();
        Current = null;
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Identitas operator: hash akun OS (bukan nama akun mentah), tanpa kata sandi.</summary>
    internal static string OperatorAccountHash() =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Environment.UserDomainName}\\{Environment.UserName}")));

    private async Task<string> EnsureOperatorAsync(SqliteConnection connection, SqliteTransaction tx, CancellationToken cancellationToken)
    {
        var hash = OperatorAccountHash();
        await using var find = connection.Command("SELECT id FROM users WHERE os_account_hash = $h", tx).With("$h", hash);
        if (await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string existing)
        {
            return existing;
        }
        var id = Guid.CreateVersion7().ToString();
        var display = string.IsNullOrWhiteSpace(Environment.UserName) ? "Local operator" : Environment.UserName;
        await using var insert = connection.Command("INSERT INTO users (id, display_name, os_account_hash, role, created_at) VALUES ($id, $n, $h, 'analyst', $t)", tx)
            .With("$id", id).With("$n", display.Length > 120 ? display[..120] : display).With("$h", hash).With("$t", DbValues.Time(clock.UtcNow));
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return id;
    }

    private async Task BackupBeforeMigrationAsync(SqliteConnection connection, WorkspaceLayout layout, CancellationToken cancellationToken)
    {
        AppPaths.CreatePrivateDirectory(layout.BackupsDirectory);
        var target = Path.Combine(layout.BackupsDirectory, $"pre-migration-{clock.UtcNow:yyyyMMddHHmmss}.db");
        await using var destination = await WorkspaceDatabase.OpenAsync(target, cancellationToken: cancellationToken).ConfigureAwait(false);
        connection.BackupDatabase(destination);
        LogPreMigrationBackup(target);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Workspace created at {Root}")]
    private partial void LogCreated(string root);

    [LoggerMessage(Level = LogLevel.Information, Message = "Workspace opened: {Root}")]
    private partial void LogOpened(string root);

    [LoggerMessage(Level = LogLevel.Information, Message = "Backup before migration: {Path}")]
    private partial void LogPreMigrationBackup(string path);
}
