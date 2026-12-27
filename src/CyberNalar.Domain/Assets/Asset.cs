namespace CyberNalar.Domain.Assets;

/// <summary>Jenis aset yang diases (kolom assets.asset_type).</summary>
public enum AssetType
{
    SourceRepository,
    WebApplication,
    Api,
    DependencyManifest,
    DesktopArtifact,
    Configuration,
}

/// <summary>Target asesmen yang terdaftar di proyek. Locator hanya dihubungi oleh pemindaian otomatis yang lolos gerbang otorisasi, cakupan, dan izin jaringan proyek (ADR-0025).</summary>
public sealed class Asset
{
    private Asset(string id, string projectId, AssetType type, string name, string locator, string? artifactSha256, string? description, DateTimeOffset createdAt)
    {
        Id = id;
        ProjectId = projectId;
        Type = type;
        Name = name;
        Locator = locator;
        ArtifactSha256 = artifactSha256;
        Description = description;
        CreatedAt = createdAt;
    }

    public string Id { get; }
    public string ProjectId { get; }
    public AssetType Type { get; }
    public string Name { get; }
    public string Locator { get; }
    public string? ArtifactSha256 { get; }
    public string? Description { get; }
    public DateTimeOffset CreatedAt { get; }

    public static Asset Create(string projectId, AssetType type, string name, string locator, string? artifactSha256, string? description, DateTimeOffset now)
    {
        var cleanLocator = Text.Required(locator, "Asset location", 2048);
        ValidateLocator(type, cleanLocator);
        var sha = string.IsNullOrWhiteSpace(artifactSha256) ? null : artifactSha256.Trim().ToLowerInvariant();
        if (sha is not null && !Text.IsSha256Hex(sha))
        {
            throw new DomainRuleException("An artifact hash must be SHA-256 (64 hexadecimal characters).");
        }
        if (sha is not null && type != AssetType.DesktopArtifact)
        {
            throw new DomainRuleException("An artifact hash is only for desktop artifact assets.");
        }
        return new Asset(Text.NewId(), Text.Required(projectId, "Project", 36), type, Text.Required(name, "Asset name", 160), cleanLocator, sha, Text.Optional(description, "Description", 2000), now);
    }

    public static Asset Restore(string id, string projectId, AssetType type, string name, string locator, string? artifactSha256, string? description, DateTimeOffset createdAt) =>
        new(id, projectId, type, name, locator, artifactSha256, description, createdAt);

    private static void ValidateLocator(AssetType type, string locator)
    {
        if (type is AssetType.WebApplication or AssetType.Api)
        {
            if (!Uri.TryCreate(locator, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                throw new DomainRuleException("A web application or API location must be a full http(s) URL, e.g. https://staging.example.edu/.");
            }
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new DomainRuleException("Do not store user names or passwords in asset URLs.");
            }
        }
    }
}
