using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Projects;

namespace CyberNalar.Application.ReadModels;

public sealed record ProjectSummary(Project Project, int AssetCount, int AssessmentCount, int FindingCount, DateOnly? AuthorizationValidUntil, bool HasActiveAuthorization);

public sealed record AssessmentSummary(Assessment Assessment, string ProjectName, int SourceCount, int FindingCount, DateTimeOffset? LastImportAt);

public sealed record FindingQuery
{
    public string? ProjectId { get; init; }
    public string? Text { get; init; }
    public IReadOnlyCollection<Severity> Severities { get; init; } = [];
    public ValidationStatus? Validation { get; init; }
    public int Offset { get; init; }
    public int Limit { get; init; } = 50;
}

public sealed record FindingListItem(
    string Id,
    string ProjectId,
    string DisplayKey,
    string Title,
    Severity Severity,
    FindingType Type,
    string? PrimaryLocation,
    string Cwe,
    string Tools,
    ValidationStatus Validation,
    HypothesisLabel? Hypothesis,
    int? RiskScore);

public sealed record FindingPage(IReadOnlyList<FindingListItem> Items, int Total, int Offset, int Limit);

public sealed record ProvenanceItem(string SourceFile, string SourceSha256, string JsonPointer, string? ToolName, string CorrelationRule);

public sealed record FindingDetail(FindingListItem Summary, string ProjectName, string? Description, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, IReadOnlyList<ProvenanceItem> Provenance);

public sealed record EvidenceQuery
{
    public string? ProjectId { get; init; }
    public string? FindingId { get; init; }
    public EvidenceType? Type { get; init; }
    public bool OnlyIntegrityFailed { get; init; }
}

public sealed record EvidenceItem(
    string Id,
    string FindingId,
    string FindingTitle,
    EvidenceType Type,
    EvidenceOrigin Origin,
    string? Summary,
    string? StoredPath,
    string? Sha256,
    long? SizeBytes,
    string? MediaType,
    bool IsSensitive,
    IntegrityStatus Integrity,
    DateTimeOffset CreatedAt);

public sealed record NewEvidence(string FindingId, EvidenceType Type, string Summary, string? StoredPath, string? Sha256, long? SizeBytes, string? MediaType, bool IsSensitive);

public sealed record ExpiringAuthorization(string ProjectId, string ProjectName, DateOnly ValidUntil, int DaysRemaining);

public sealed record DashboardSnapshot(
    int ActiveProjects,
    int AssessmentCount,
    int FindingCount,
    IReadOnlyDictionary<Severity, int> BySeverity,
    IReadOnlyDictionary<ValidationStatus, int> ByValidation,
    IReadOnlyList<ExpiringAuthorization> ExpiringAuthorizations);

public enum SearchResultKind
{
    Project,
    Asset,
    Assessment,
    Finding,
}

public sealed record SearchResult(SearchResultKind Kind, string Id, string? ProjectId, string Title, string Subtitle);
