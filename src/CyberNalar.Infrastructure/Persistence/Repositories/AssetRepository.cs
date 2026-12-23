using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain.Assets;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

public sealed class AssetRepository(WorkspaceDatabase db, IClock clock) : IAssetRepository
{
    private const string Select = "SELECT id, project_id, asset_type, name, locator, artifact_sha256, description, created_at FROM assets";

    public Task<IReadOnlyList<Asset>> ListByProjectAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<Asset>>(async c =>
        {
            await using var cmd = c.Command($"{Select} WHERE project_id = $p ORDER BY name").With("$p", projectId);
            return await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<Asset?> GetAsync(string assetId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"{Select} WHERE id = $id").With("$id", assetId);
            return (await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        }, cancellationToken);

    public Task AddAsync(Asset asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return db.WriteAsync(async (c, tx) =>
        {
            await InsertAsync(c, tx, asset, cancellationToken).ConfigureAwait(false);
            await db.AuditAsync(c, tx, clock, "asset.registered", "asset", asset.Id, asset.ProjectId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    internal static async Task InsertAsync(SqliteConnection c, SqliteTransaction tx, Asset asset, CancellationToken cancellationToken)
    {
        await using var cmd = c.Command("INSERT INTO assets (id, project_id, asset_type, name, locator, artifact_sha256, description, created_at) VALUES ($id, $p, $t, $n, $l, $s, $d, $at)", tx)
            .With("$id", asset.Id).With("$p", asset.ProjectId).With("$t", DbValues.Enum(asset.Type)).With("$n", asset.Name).With("$l", asset.Locator)
            .With("$s", asset.ArtifactSha256).With("$d", asset.Description).With("$at", DbValues.Time(asset.CreatedAt));
        await ProjectRepository.ExecuteUniqueAsync(cmd, "An asset with the same type and location is already registered.", cancellationToken).ConfigureAwait(false);
    }

    public Task RemoveAsync(Asset asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("DELETE FROM assets WHERE id = $id", tx).With("$id", asset.Id))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await db.AuditAsync(c, tx, clock, "asset.removed", "asset", asset.Id, asset.ProjectId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static Asset Map(SqliteDataReader r) => Asset.Restore(r.GetString(0), r.GetString(1), DbValues.ParseEnum<AssetType>(r.GetString(2)), r.GetString(3), r.GetString(4), r.GetNullableString(5), r.GetNullableString(6), DbValues.ParseTime(r.GetString(7)));
}
