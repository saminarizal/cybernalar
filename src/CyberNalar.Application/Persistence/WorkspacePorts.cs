using CyberNalar.Domain.Workspaces;

namespace CyberNalar.Application.Persistence;

/// <summary>Membuat, membuka, dan menutup workspace (satu berkas SQLite per workspace).</summary>
public interface IWorkspaceManager
{
    WorkspaceProfile? Current { get; }

    event EventHandler? CurrentChanged;

    /// <summary>Membuat folder workspace, basis data, menerapkan migrasi, dan mencatat operator.</summary>
    Task<WorkspaceProfile> CreateAsync(string name, string rootPath, bool offlineMode, int? retentionDays, CancellationToken cancellationToken = default);

    Task<WorkspaceProfile> OpenAsync(string rootPath, CancellationToken cancellationToken = default);

    Task UpdateAsync(WorkspaceProfile profile, CancellationToken cancellationToken = default);

    void Close();

    bool Exists(string rootPath);
}

public sealed record MigrationInfo(int Version, string Name, string Checksum, DateTimeOffset AppliedAt);

public sealed record DatabaseInfo(string DatabasePath, long SizeBytes, int SchemaVersion, IReadOnlyList<MigrationInfo> Migrations, bool IntegrityOk, string SqliteVersion);

public sealed record BackupInfo(string Path, DateTimeOffset CreatedAt, long SizeBytes, bool Encrypted);

public sealed record AuditVerification(int EntryCount, bool IsIntact, long? FirstBrokenSeq);

/// <summary>Pemeliharaan basis data lokal: info, integritas, cadangan, pemulihan, verifikasi audit.</summary>
public interface IDatabaseMaintenance
{
    Task<DatabaseInfo> GetInfoAsync(CancellationToken cancellationToken = default);

    Task<BackupInfo> CreateBackupAsync(string? passphrase, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BackupInfo>> ListBackupsAsync(CancellationToken cancellationToken = default);

    /// <summary>Memulihkan cadangan setelah memvalidasinya; basis data lama disimpan sebagai salinan pra-pemulihan.</summary>
    Task RestoreAsync(string backupPath, string? passphrase, CancellationToken cancellationToken = default);

    Task<AuditVerification> VerifyAuditChainAsync(CancellationToken cancellationToken = default);
}
