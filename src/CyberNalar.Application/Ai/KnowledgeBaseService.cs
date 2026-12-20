using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain;

namespace CyberNalar.Application.Ai;

public sealed record KbSourceView(string SourceId, string Title, string Publisher, string License, string LicenseUrl, string Homepage, string Kind,
    string? ActiveVersion, DateTimeOffset? IngestedAt, int? DocCount, int? ChunkCount, int SupersededVersions);

public sealed record KbCatalogView(IReadOnlyList<KbSourceView> Sources, string SnapshotId, IReadOnlyList<string> IndexModes, string? EmbedModel, DateTimeOffset? IndexedAt, int IndexedChunks);

public sealed record KbHitView(int Rank, double Score, string SourceId, string Version, string Title, string Section, string Uri, string License, string Text, IReadOnlyList<int> CweIds);

/// <summary>
/// Basis pengetahuan RAG (ADR-0020): katalog sumber berlisensi dan berversi, pencarian, impor dari berkas lokal,
/// pembaruan dari situs resmi (hanya bila workspace tidak luring), dan pembangunan indeks turunan.
/// </summary>
public sealed class KnowledgeBaseService(IAiRepository ai, IWorkspaceManager workspaces, IContentStore content, EngineJobRunner jobs, IEngineClient engine)
{
    public static IReadOnlyList<string> OfficialSources { get; } = ["mitre-cwe", "owasp-cheatsheets", "owasp-top10-2025", "nist-sp-800-218"];

    public async Task<KbCatalogView> CatalogAsync(CancellationToken cancellationToken = default)
    {
        await jobs.EnsureEngineAsync(Workspace().RootPath, cancellationToken).ConfigureAwait(false);
        var res = await engine.SendJsonAsync(HttpMethod.Get, "v1/kb", null, null, cancellationToken).ConfigureAwait(false);
        var catalogSources = res["catalog"]?["sources"] as JsonObject ?? [];
        var sources = new List<KbSourceView>();
        foreach (var meta in (res["registry"] as JsonArray ?? []).OfType<JsonObject>().Concat(UserSources(catalogSources)))
        {
            var id = meta["source_id"]!.GetValue<string>();
            var versions = (catalogSources[id]?["versions"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var active = versions.FirstOrDefault(v => v["status"]?.GetValue<string>() == "active");
            sources.Add(new KbSourceView(id, Str(meta, "title"), Str(meta, "publisher"), Str(meta, "license"), Str(meta, "license_url"), Str(meta, "homepage"), Str(meta, "kind"),
                active?["version"]?.GetValue<string>(), active?["ingested_at"] is { } at ? DateTimeOffset.Parse(at.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture) : null,
                active?["doc_count"]?.GetValue<int>(), active?["chunk_count"]?.GetValue<int>(), versions.Count(v => v["status"]?.GetValue<string>() == "superseded")));
        }
        var index = res["catalog"]?["index"] as JsonObject;
        return new KbCatalogView(sources, res["snapshot_id"]?.GetValue<string>() ?? "empty",
            (index?["modes"] as JsonArray ?? []).Select(m => m!.GetValue<string>()).ToList(), index?["embed_model"]?.GetValue<string>(),
            index?["built_at"] is { } built ? DateTimeOffset.Parse(built.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture) : null,
            index?["chunk_count"]?.GetValue<int>() ?? 0);
    }

    public async Task<IReadOnlyList<KbHitView>> SearchAsync(string query, int k = 8, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
        {
            return [];
        }
        await jobs.EnsureEngineAsync(Workspace().RootPath, cancellationToken).ConfigureAwait(false);
        var settings = await ai.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        var body = new JsonObject { ["query"] = query.Trim(), ["k"] = Math.Clamp(k, 1, 20), ["mode"] = "hybrid" };
        if (settings.EmbeddingProvider() is { } embedding)
        {
            body["embedding_provider"] = embedding;
        }
        JsonNode res;
        try
        {
            res = await engine.SendJsonAsync(HttpMethod.Post, "v1/kb/search", body, null, cancellationToken).ConfigureAwait(false);
        }
        catch (EngineProblemException ex) when (ex.Problem.Code == "model_unavailable" && body.ContainsKey("embedding_provider"))
        {
            // Model embedding lokal tidak berjalan: pencarian leksikal tetap tersedia.
            body.Remove("embedding_provider");
            body["mode"] = "bm25";
            res = await engine.SendJsonAsync(HttpMethod.Post, "v1/kb/search", body, null, cancellationToken).ConfigureAwait(false);
        }
        return (res["hits"] as JsonArray ?? []).OfType<JsonObject>().Select(h => new KbHitView(
            h["rank"]!.GetValue<int>(), h["score"]!.GetValue<double>(), Str(h, "source_id"), Str(h, "version"), Str(h, "title"), Str(h, "section"),
            Str(h, "uri"), Str(h, "license"), Str(h, "text"), (h["cwe_ids"] as JsonArray ?? []).Select(c => c!.GetValue<int>()).ToList())).ToList();
    }

    /// <summary>Memuat sumber dari berkas lokal (zip repo OWASP, XML/zip CWE, PDF NIST, atau dokumen pengguna berlisensi).</summary>
    public async Task<JsonObject> ImportFileAsync(string sourceId, string filePath, string? userTitle = null, string? userLicense = null, IProgress<AiJobProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var ws = Workspace();
        if (sourceId == "user-document" && (string.IsNullOrWhiteSpace(userTitle) || string.IsNullOrWhiteSpace(userLicense)))
        {
            throw new DomainRuleException("Dokumen pengguna wajib memiliki judul dan lisensi.");
        }
        var stored = await content.ImportAsync(filePath, "kb", cancellationToken).ConfigureAwait(false);
        await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);
        var payload = new JsonObject { ["source_id"] = sourceId, ["path"] = stored.RelativePath };
        if (sourceId == "user-document")
        {
            payload["user_meta"] = new JsonObject { ["title"] = userTitle!.Trim(), ["license"] = userLicense!.Trim() };
        }
        var result = await jobs.RunAsync("kb.ingest", payload, null, progress, cancellationToken).ConfigureAwait(false);
        await AuditAsync("kb.source.imported", sourceId, result, cancellationToken).ConfigureAwait(false);
        await RebuildIndexAsync(progress, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Mengunduh versi terbaru dari situs resmi penerbit. Ditolak saat workspace dalam mode luring.</summary>
    public async Task<JsonObject> UpdateOfficialAsync(string sourceId, IProgress<AiJobProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var ws = Workspace();
        if (ws.OfflineMode)
        {
            throw new DomainRuleException("Mode luring workspace aktif: pembaruan dari internet dinonaktifkan. Impor dari berkas lokal sebagai gantinya.");
        }
        if (!OfficialSources.Contains(sourceId))
        {
            throw new DomainRuleException("Sumber ini tidak memiliki unduhan resmi lengkap; impor dari berkas.");
        }
        await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);
        var result = await jobs.RunAsync("kb.ingest", new JsonObject { ["source_id"] = sourceId, ["allow_network"] = true }, null, progress, cancellationToken).ConfigureAwait(false);
        await AuditAsync("kb.source.updated", sourceId, result, cancellationToken).ConfigureAwait(false);
        await RebuildIndexAsync(progress, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<JsonObject> RebuildIndexAsync(IProgress<AiJobProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var settings = await ai.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        var payload = new JsonObject();
        if (settings.EmbeddingProvider() is { } embedding)
        {
            payload["embedding_provider"] = embedding;
        }
        try
        {
            return await jobs.RunAsync("kb.index", payload, null, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (EngineProblemException ex) when (ex.Problem.Code == "model_unavailable" && payload.ContainsKey("embedding_provider"))
        {
            // Tanpa model embedding lokal, indeks BM25 tetap dibangun; pencarian vektor menunggu model tersedia.
            return await jobs.RunAsync("kb.index", new JsonObject(), null, progress, cancellationToken).ConfigureAwait(false);
        }
    }

    private Domain.Workspaces.WorkspaceProfile Workspace() => workspaces.Current ?? throw new InvalidOperationException("Workspace belum dibuka.");

    private Task AuditAsync(string action, string sourceId, JsonObject result, CancellationToken cancellationToken)
    {
        var snap = result["snapshot"] as JsonObject;
        var details = new JsonObject
        {
            ["version"] = snap?["version"]?.DeepClone(),
            ["unchanged"] = snap?["unchanged"]?.DeepClone(),
            ["doc_count"] = snap?["doc_count"]?.DeepClone(),
            ["diff"] = snap?["diff"]?.DeepClone(),
            ["license"] = result["license"]?.DeepClone(),
        };
        return ai.AuditAsync(action, "kb_source", sourceId, null, details.ToJsonString(), cancellationToken);
    }

    private static IEnumerable<JsonObject> UserSources(JsonObject catalogSources) =>
        catalogSources.Where(kv => kv.Key.StartsWith("user-", StringComparison.Ordinal) && kv.Value?["meta"] is JsonObject)
            .Select(kv => (JsonObject)kv.Value!["meta"]!.DeepClone());

    private static string Str(JsonObject o, string key) => o[key]?.GetValue<string>() ?? string.Empty;
}
