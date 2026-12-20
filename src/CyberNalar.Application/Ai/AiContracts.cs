using System.Text.Json.Nodes;
using CyberNalar.Domain.Ai;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Application.Ai;

/// <summary>Konfigurasi penyedia model untuk workspace ini. Kredensial TIDAK termasuk (ADR-0013, ADR-0015).</summary>
public sealed record AiProviderSettings(
    string Kind,
    string BaseUrl,
    string Model,
    string? EmbedModel,
    int ContextLength = 8192,
    bool? Think = null,
    int TimeoutSeconds = 300)
{
    /// <summary>Bawaan: Ollama lokal. qwen3:4b berlisensi Apache-2.0; penalaran panjang dimatikan untuk keluaran JSON.</summary>
    public static AiProviderSettings Default { get; } = new(AiLocalityRule.Ollama, "http://127.0.0.1:11434", "qwen3:4b", "nomic-embed-text", 8192, false, 300);

    public AiLocality Locality => AiLocalityRule.Classify(Kind, BaseUrl, Model);

    /// <summary>Nama entri kredensial di penyimpan rahasia (bukan kuncinya).</summary>
    public string CredentialKey => $"cybernalar/ai/{Kind}";

    public JsonObject ToEngine()
    {
        var o = new JsonObject
        {
            ["kind"] = Kind,
            ["base_url"] = BaseUrl,
            ["model"] = Model,
            ["timeout_s"] = Math.Clamp(TimeoutSeconds, 5, 900),
            ["context_length"] = Math.Clamp(ContextLength, 2048, 131072),
        };
        if (!string.IsNullOrWhiteSpace(EmbedModel))
        {
            o["embed_model"] = EmbedModel;
        }
        if (Think is { } think)
        {
            o["think"] = think;
        }
        return o;
    }

    /// <summary>Penyedia embedding untuk retrieval: hanya bila model embedding lokal tersedia.</summary>
    public JsonObject? EmbeddingProvider() =>
        Kind == AiLocalityRule.Ollama && Locality == AiLocality.Local && !string.IsNullOrWhiteSpace(EmbedModel)
            ? new JsonObject { ["kind"] = Kind, ["base_url"] = BaseUrl, ["model"] = EmbedModel, ["embed_model"] = EmbedModel, ["timeout_s"] = 120 }
            : null;
}

public sealed record AiConnectionResult(bool Reachable, AiLocality Locality, bool ModelAvailable, bool? EmbedModelAvailable, double LatencyMs, IReadOnlyList<string> Models, string? Error);

public sealed record AiModelView(string Id, string Name, string Version, string Kind, string Provider, AiLocality Locality, string? EndpointHost, DateTimeOffset RegisteredAt);

public sealed record ConsentView(string Id, string ProjectId, string ModelId, string ModelName, string Purpose, IReadOnlyList<string> DataCategories, string RedactionProfile, DateTimeOffset GrantedAt, DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt)
{
    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

public sealed record NewConsent(string Id, string ProjectId, string ModelId, string Purpose, IReadOnlyList<string> DataCategories, string RedactionProfile, DateTimeOffset GrantedAt, DateTimeOffset ExpiresAt);

public sealed record AiReferenceView(string RefId, string ChunkId, string SourceId, string SourceVersion, string Title, string Section, string Uri, string License, double? Score, bool Cited);

public sealed record AiReviewItemView(string ItemPath, AiItemVerdict Verdict, string? Note);

public sealed record AiReviewView(string Id, AiReviewVerdict Verdict, string Note, DateTimeOffset ReviewedAt, IReadOnlyList<AiReviewItemView> Items);

/// <summary>Satu analisis AI tersimpan (append-only). <see cref="Output"/> adalah keluaran setelah pemeriksaan grounding.</summary>
public sealed record AiAnalysisView(
    string Id,
    string? FindingId,
    string? AssessmentId,
    string Kind,
    string Status,
    HypothesisLabel? Label,
    string? ErrorCode,
    JsonObject? Output,
    JsonObject? Grounding,
    JsonArray? Usage,
    string ModelName,
    string Provider,
    AiLocality Locality,
    bool DataLeftDevice,
    string? PromptVersion,
    string? KbSnapshotId,
    int VersionNo,
    DateTimeOffset CreatedAt,
    IReadOnlyList<AiReferenceView> References,
    IReadOnlyList<AiReviewView> Reviews);

public sealed record AiQueueItem(string FindingId, string DisplayKey, string Title, Severity Severity, ValidationStatus Validation, HypothesisLabel? Label, DateTimeOffset? AnalyzedAt, int? PriorityRank);

public sealed record NewAiAnalysis(
    string Id,
    string? FindingId,
    string? RelatedFindingId,
    string? AssessmentId,
    string ProjectId,
    string ModelId,
    string Kind,
    string Status,
    string? Label,
    string ExplanationMethod,
    string? NarrationText,
    string? OutputJson,
    string? GroundingJson,
    string? UsageJson,
    string? RetrievalJson,
    string? PromptVersion,
    string? PromptSha256,
    string? KbSnapshotId,
    string InputFingerprint,
    int? Seed,
    string EngineVersion,
    bool DataLeftDevice,
    string? ConsentId,
    string? ErrorCode,
    int VersionNo,
    string? SupersedesId,
    DateTimeOffset CreatedAt,
    IReadOnlyList<AiReferenceView> References);

public sealed record NewAiReview(string Id, string AnalysisId, string ProjectId, AiAnalysisReview Review, DateTimeOffset ReviewedAt);

/// <summary>Fakta prioritas satu temuan dari workspace (docs/16 §2).</summary>
public sealed record PriorityFacts(string FindingId, Severity Severity, string? ToolConfidence, int ToolCount, ValidationStatus Validation, HypothesisLabel? AiLabel, int? AssetCriticality, bool? Kev, double? Epss);

public sealed record PriorityItemView(string FindingId, string DisplayKey, string Title, int Rank, double Score, double? TechnicalSeverity, Severity Severity, JsonArray Components, JsonObject Why);

public sealed record PriorityRankingView(
    string Id,
    string ProjectId,
    PriorityMethod Method,
    string MethodVersion,
    PriorityWeighting Weighting,
    JsonObject Weights,
    JsonObject Criteria,
    bool UseAiHypothesis,
    JsonObject? Sensitivity,
    JsonArray Excluded,
    DateTimeOffset CreatedAt,
    IReadOnlyList<PriorityItemView> Items);

public sealed record NewPriorityRanking(
    string Id,
    string ProjectId,
    PriorityMethod Method,
    string MethodVersion,
    PriorityWeighting Weighting,
    string WeightsJson,
    string CriteriaJson,
    string MissingStrategy,
    bool UseAiHypothesis,
    string? SensitivityJson,
    string ExcludedJson,
    string EngineVersion,
    DateTimeOffset CreatedAt,
    IReadOnlyList<(string FindingId, int Rank, double Score, double? TechnicalSeverity, string ComponentsJson, string WhyJson)> Items);

/// <summary>Port penyimpanan AI: pengaturan, model, persetujuan, analisis, tinjauan, dan peringkat.</summary>
public interface IAiRepository
{
    Task<AiProviderSettings> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task SaveSettingsAsync(AiProviderSettings settings, CancellationToken cancellationToken = default);
    Task<string> EnsureModelAsync(string name, string version, string kind, string provider, AiLocality locality, string? endpointHost, DateTimeOffset now, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiModelView>> ListModelsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConsentView>> ConsentsAsync(string projectId, CancellationToken cancellationToken = default);
    Task AddConsentAsync(NewConsent consent, CancellationToken cancellationToken = default);
    Task RevokeConsentAsync(string consentId, DateTimeOffset now, CancellationToken cancellationToken = default);
    Task<(string Id, int VersionNo)?> LatestAnalysisAsync(string? findingId, string? assessmentId, string kind, CancellationToken cancellationToken = default);
    Task SaveAnalysisAsync(NewAiAnalysis analysis, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiAnalysisView>> AnalysesAsync(string findingId, CancellationToken cancellationToken = default);
    Task<AiAnalysisView?> GetAnalysisAsync(string analysisId, CancellationToken cancellationToken = default);
    Task<string?> AnalysisProjectAsync(string analysisId, CancellationToken cancellationToken = default);
    Task AddReviewAsync(NewAiReview review, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiQueueItem>> QueueAsync(string projectId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PriorityFacts>> PriorityFactsAsync(string projectId, CancellationToken cancellationToken = default);
    Task SavePriorityRankingAsync(NewPriorityRanking ranking, CancellationToken cancellationToken = default);
    Task<PriorityRankingView?> LatestPriorityRankingAsync(string projectId, CancellationToken cancellationToken = default);
    Task AuditAsync(string action, string objectType, string objectId, string? projectId, string detailsJson, CancellationToken cancellationToken = default);
}

public sealed class AiOperationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
