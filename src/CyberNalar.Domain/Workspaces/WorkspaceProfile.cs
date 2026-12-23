namespace CyberNalar.Domain.Workspaces;

/// <summary>Satu workspace = satu berkas basis data dan satu folder data (ADR-0012).</summary>
public sealed record WorkspaceProfile
{
    public const int MinimumRetentionDays = 30;

    private WorkspaceProfile(string id, string name, string rootPath, bool offlineMode, int? retentionDays)
    {
        Id = id;
        Name = name;
        RootPath = rootPath;
        OfflineMode = offlineMode;
        RetentionDays = retentionDays;
    }

    public string Id { get; }
    public string Name { get; }
    public string RootPath { get; }
    public bool OfflineMode { get; }

    /// <summary>Retensi proyek yang diarsipkan; null berarti disimpan sampai dihapus manual.</summary>
    public int? RetentionDays { get; }

    public static WorkspaceProfile Create(string name, string rootPath, bool offlineMode, int? retentionDays) =>
        Restore(Text.NewId(), name, rootPath, offlineMode, retentionDays);

    public static WorkspaceProfile Restore(string id, string name, string rootPath, bool offlineMode, int? retentionDays)
    {
        var cleanName = Text.Required(name, "Workspace name", 80);
        var cleanPath = Text.Required(rootPath, "Data location", 1024);
        if (!Path.IsPathFullyQualified(cleanPath))
        {
            throw new DomainRuleException("The data location must be an absolute path.");
        }
        if (retentionDays is < MinimumRetentionDays)
        {
            throw new DomainRuleException($"Retention must be at least {Counted.Of(MinimumRetentionDays, "day")}.");
        }
        return new WorkspaceProfile(id, cleanName, cleanPath, offlineMode, retentionDays);
    }

    public WorkspaceProfile WithOfflineMode(bool offline) => new(Id, Name, RootPath, offline, RetentionDays);
}
