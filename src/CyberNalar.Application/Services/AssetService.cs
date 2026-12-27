using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain.Assets;

namespace CyberNalar.Application.Services;

public sealed record RegisterAssetCommand(string ProjectId, AssetType Type, string Name, string Locator, string? ArtifactSha256, string? Description);

/// <summary>Pendaftaran aset. Lokasi aset hanya dihubungi oleh pemindaian otomatis yang lolos gerbang (ADR-0025).</summary>
public sealed class AssetService(IAssetRepository assets, ProjectService projects, IClock clock, IDataChangeNotifier changes)
{
    public async Task<Asset> RegisterAsync(RegisterAssetCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var project = await projects.RequireAsync(command.ProjectId, cancellationToken).ConfigureAwait(false);
        project.EnsureActive();
        var asset = Asset.Create(project.Id, command.Type, command.Name, command.Locator, command.ArtifactSha256, command.Description, clock.UtcNow);
        await assets.AddAsync(asset, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("asset", project.Id));
        return asset;
    }

    public async Task RemoveAsync(string assetId, CancellationToken cancellationToken = default)
    {
        var asset = await assets.GetAsync(assetId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Asset not found.");
        var project = await projects.RequireAsync(asset.ProjectId, cancellationToken).ConfigureAwait(false);
        project.EnsureActive();
        await assets.RemoveAsync(asset, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("asset", asset.ProjectId));
    }
}
