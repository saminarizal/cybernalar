using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Remediation;

namespace CyberNalar.Application.ReadModels;

public sealed record ProjectSummary(Project Project, int AssetCount, int AssessmentCount, int FindingCount, DateOnly? AuthorizationValidUntil, bool HasActiveAuthorization);

public sealed record AssessmentSummary(Assessment Assessment, string ProjectName, int SourceCount, int FindingCount, DateTimeOffset? LastImportAt);

/// <summary>Asal kesimpulan atas temuan: hasil alat yang belum diputuskan, atau sudah diputuskan analis.</summary>
public enum FindingOrigin
{
    All,

    /// <summary>Hanya dilaporkan alat; status validasi masih terbuka (belum/sedang ditinjau, perlu investigasi).</summary>
    ScannerReported,

    /// <summary>Sudah diputuskan analis (terkonfirmasi, positif palsu, duplikat, risiko diterima, ...).</summary>
    HumanValidated,
}

public enum FindingSort
{
    SeverityDesc,
    DetectedNewest,
    DetectedOldest,
    TitleAsc,
    ValidationStatus,
}

public enum FindingGrouping
{
    None,
    Severity,
    Type,
    Validation,
    Tool,
    Asset,
    Cwe,
}

public sealed record FindingQuery
{
    public string? ProjectId { get; init; }
    public string? AssessmentId { get; init; }
    public string? AssetId { get; init; }
    public string? Text { get; init; }
    public IReadOnlyCollection<Severity> Severities { get; init; } = [];
    public IReadOnlyCollection<FindingType> Types { get; init; } = [];
    public ValidationStatus? Validation { get; init; }
    public FindingOrigin Origin { get; init; } = FindingOrigin.All;
    public string? Tool { get; init; }
    public int? Cwe { get; init; }
    public FindingSort Sort { get; init; } = FindingSort.SeverityDesc;
    public FindingGrouping Grouping { get; init; } = FindingGrouping.None;
    public int Offset { get; init; }
    public int Limit { get; init; } = 50;
}

/// <summary>Satu kelompok hasil pengelompokan beserta jumlahnya.</summary>
public sealed record FindingGroup(string Key, string Label, int Count);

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
    double? PriorityScore)
{
    /// <summary>Peringkat (1 = tertinggi), metode (topsis, prio_v1, severity_only), dan waktu dari peringkat prioritas terakhir.</summary>
    public int? PriorityRank { get; init; }
    public string? PriorityMethod { get; init; }
    public DateTimeOffset? PriorityAt { get; init; }

    public string? AssetName { get; init; }
    public string? ReportedConfidence { get; init; }
    public DateTimeOffset FirstSeenAt { get; init; }
    public int SourceCount { get; init; }
    public string? DuplicateOfKey { get; init; }

    /// <summary>Status tugas remediasi terbaru (remediation_tasks); null bila belum ada tugas.</summary>
    public string? RemediationStatus { get; init; }

    /// <summary>Kunci kelompok untuk pengelompokan yang diminta (diisi oleh kueri).</summary>
    public string GroupKey { get; init; } = "";

    public bool IsHumanValidated => Domain.Findings.ValidationPolicy.IsDecided(Validation);
}

public sealed record FindingPage(IReadOnlyList<FindingListItem> Items, int Total, int Offset, int Limit);

public sealed record ProvenanceItem(string SourceFile, string SourceSha256, string JsonPointer, string? ToolName, string CorrelationRule);

/// <summary>Satu hasil mentah pembentuk temuan, apa adanya dari alat beserta field ternormalisasi.</summary>
public sealed record RawResultView(
    string Id,
    string SourceId,
    string SourceFile,
    string SourceSha256,
    string? DetectedFormat,
    string JsonPointer,
    string? Tool,
    string? RuleId,
    string? ReportedLevel,
    Severity ReportedSeverity,
    string? ReportedConfidence,
    string? Message,
    string? Location,
    string? Snippet,
    string? HelpUri,
    string? Package,
    string? WebRequest,
    IReadOnlyList<string> VulnIds,
    IReadOnlyList<int> CweIds,
    bool SecretMasked,
    string ScopeDecision,
    string CorrelationRule,
    string RawSha256,
    DateTimeOffset ImportedAt);

public enum FindingHistoryKind
{
    Detected,
    Correlated,
    Validation,
    Evidence,
}

/// <summary>Satu peristiwa dalam riwayat temuan.</summary>
public sealed record FindingHistoryEntry(DateTimeOffset At, FindingHistoryKind Kind, string Title, string? Detail, string? Actor);

/// <summary>Satu keputusan validasi analis (append-only).</summary>
public sealed record ValidationDecisionView(
    string Id,
    ValidationStatus Status,
    string Reason,
    string DecidedBy,
    DateTimeOffset DecidedAt,
    string? DuplicateOfFindingId,
    string? DuplicateOfKey,
    string? DecisionOwner,
    DateOnly? ReviewOn,
    int EvidenceCount);

/// <summary>Temuan lain di proyek yang sama yang mungkin duplikat (CWE/ID kerentanan dan lokasi berkas sama).</summary>
public sealed record DuplicateCandidate(string FindingId, string DisplayKey, string Title, string? AssetName, string Reason, ValidationStatus Validation);

public sealed record FindingDetail(FindingListItem Summary, string ProjectName, string? Description, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, IReadOnlyList<ProvenanceItem> Provenance)
{
    public IReadOnlyList<string> VulnIds { get; init; } = [];
}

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
    IReadOnlyList<ExpiringAuthorization> ExpiringAuthorizations)
{
    /// <summary>Temuan yang belum selesai: bukan positif palsu, duplikat, tidak berlaku, perbaikan terverifikasi, atau risiko diterima.</summary>
    public int Unresolved { get; init; }

    /// <summary>Severity alat dari temuan yang belum selesai.</summary>
    public IReadOnlyDictionary<Severity, int> UnresolvedBySeverity { get; init; } = new Dictionary<Severity, int>();

    public IReadOnlyDictionary<RemediationStatus, int> RemediationByStatus { get; init; } = new Dictionary<RemediationStatus, int>();
    public int RemediationOverdue { get; init; }
    public DashboardCoverage Coverage { get; init; } = new(0, 0, 0, 0, 0, 0);
    public DashboardAiStatus Ai { get; init; } = new(0, 0, 0, 0, new Dictionary<string, int>());
    public IReadOnlyList<DashboardPriority> TopPriorities { get; init; } = [];
    public IReadOnlyList<DashboardActivity> Activity { get; init; } = [];
    public int ActivityLast7Days { get; init; }
}

/// <summary>Cakupan asesmen: aset dan asesmen yang sudah punya hasil alat terimpor; temuan yang punya keputusan manusia.</summary>
public sealed record DashboardCoverage(int Assets, int AssetsWithImports, int Assessments, int AssessmentsWithImports, int Findings, int FindingsDecided);

/// <summary>Analisis AI: temuan yang punya analisis terakhir yang selesai, jumlah analisis, yang sudah ditinjau, dan yang datanya keluar perangkat.</summary>
public sealed record DashboardAiStatus(int FindingsAnalyzed, int Analyses, int Reviewed, int DataLeftDevice, IReadOnlyDictionary<string, int> LatestLabels);

public sealed record DashboardPriority(string FindingId, string DisplayKey, string Title, Severity Severity, int Rank, double Score, string ProjectName);

public sealed record DashboardActivity(DateTimeOffset At, string Action, string ObjectType, string? ProjectName);

public enum SearchResultKind
{
    Project,
    Asset,
    Assessment,
    Finding,
}

public sealed record SearchResult(SearchResultKind Kind, string Id, string? ProjectId, string Title, string Subtitle);
