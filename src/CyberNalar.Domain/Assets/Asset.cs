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

/// <summary>Target asesmen yang terdaftar di proyek. Aplikasi tidak pernah menghubungi locator ini.</summary>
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
        var cleanLocator = Text.Required(locator, "Lokasi aset", 2048);
        ValidateLocator(type, cleanLocator);
        var sha = string.IsNullOrWhiteSpace(artifactSha256) ? null : artifactSha256.Trim().ToLowerInvariant();
        if (sha is not null && !Text.IsSha256Hex(sha))
        {
            throw new DomainRuleException("Hash artefak harus SHA-256 (64 karakter heksadesimal).");
        }
        if (sha is not null && type != AssetType.DesktopArtifact)
        {
            throw new DomainRuleException("Hash artefak hanya untuk aset artefak desktop.");
        }
        return new Asset(Text.NewId(), Text.Required(projectId, "Proyek", 36), type, Text.Required(name, "Nama aset", 160), cleanLocator, sha, Text.Optional(description, "Deskripsi", 2000), now);
    }

    public static Asset Restore(string id, string projectId, AssetType type, string name, string locator, string? artifactSha256, string? description, DateTimeOffset createdAt) =>
        new(id, projectId, type, name, locator, artifactSha256, description, createdAt);

    private static void ValidateLocator(AssetType type, string locator)
    {
        if (type is AssetType.WebApplication or AssetType.Api)
        {
            if (!Uri.TryCreate(locator, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                throw new DomainRuleException("Lokasi aplikasi web atau API harus URL http(s) lengkap, mis. https://staging.example.ac.id/.");
            }
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new DomainRuleException("Jangan menyimpan nama pengguna atau kata sandi di URL aset.");
            }
        }
    }
}
