namespace CyberNalar.Domain.Projects;

public enum ProjectStatus
{
    Active,
    Archived,
}

/// <summary>Satu penugasan berizin; induk aset, otorisasi, cakupan, dan asesmen.</summary>
public sealed class Project
{
    private Project(string id, string name, string assetOwner, string? purpose, ProjectStatus status, DateTimeOffset createdAt, DateTimeOffset updatedAt, DateTimeOffset? archivedAt)
    {
        Id = id;
        Name = name;
        AssetOwner = assetOwner;
        Purpose = purpose;
        Status = status;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        ArchivedAt = archivedAt;
    }

    public string Id { get; }
    public string Name { get; private set; }
    public string AssetOwner { get; private set; }
    public string? Purpose { get; private set; }
    public ProjectStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }

    public bool IsArchived => Status == ProjectStatus.Archived;

    public static Project Create(string name, string assetOwner, string? purpose, DateTimeOffset now) =>
        new(Text.NewId(), Text.Required(name, "Project name", 160), Text.Required(assetOwner, "Asset owner", 200), Text.Optional(purpose, "Purpose", 2000), ProjectStatus.Active, now, now, null);

    public static Project Restore(string id, string name, string assetOwner, string? purpose, ProjectStatus status, DateTimeOffset createdAt, DateTimeOffset updatedAt, DateTimeOffset? archivedAt) =>
        new(id, name, assetOwner, purpose, status, createdAt, updatedAt, archivedAt);

    public void UpdateDetails(string name, string assetOwner, string? purpose, DateTimeOffset now)
    {
        EnsureActive();
        Name = Text.Required(name, "Project name", 160);
        AssetOwner = Text.Required(assetOwner, "Asset owner", 200);
        Purpose = Text.Optional(purpose, "Purpose", 2000);
        UpdatedAt = now;
    }

    public void Archive(DateTimeOffset now)
    {
        EnsureActive();
        Status = ProjectStatus.Archived;
        ArchivedAt = now;
        UpdatedAt = now;
    }

    public void Unarchive(DateTimeOffset now)
    {
        if (!IsArchived)
        {
            throw new DomainRuleException("The project is not archived.");
        }
        Status = ProjectStatus.Active;
        ArchivedAt = null;
        UpdatedAt = now;
    }

    public void EnsureActive()
    {
        if (IsArchived)
        {
            throw new DomainRuleException("The project is already archived and cannot be changed.");
        }
    }
}
