using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;
using CyberNalar.Domain.Reports;

namespace CyberNalar.Application.Reports;

public enum EvidenceDetail
{
    /// <summary>Hanya jumlah bukti per temuan.</summary>
    None,

    /// <summary>Jenis, ringkasan, dan SHA-256 setiap bukti.</summary>
    Summary,

    /// <summary>Ringkasan ditambah potongan isi teks yang diredaksi dan dibatasi panjangnya.</summary>
    Excerpt,
}

/// <summary>Kustomisasi satu versi laporan; disimpan bersama versi agar dapat dibuat ulang.</summary>
public sealed record ReportCustomization
{
    public required string Title { get; init; }
    public string? Organization { get; init; }
    public string? PreparedBy { get; init; }
    public string Classification { get; init; } = "Confidential — for the asset owner";
    public required IReadOnlyList<ReportSection> Sections { get; init; }
    public string? AssessmentId { get; init; }

    /// <summary>Temuan yang dipilih; null = semua temuan proyek/asesmen.</summary>
    public IReadOnlyList<string>? FindingIds { get; init; }

    public bool IncludeUnverified { get; init; } = true;
    public bool IncludeRejected { get; init; }
    public bool IncludeAiHypotheses { get; init; } = true;
    public EvidenceDetail Evidence { get; init; } = EvidenceDetail.Summary;
    public RedactionOptions Redaction { get; init; } = RedactionOptions.Default;
    public string? ExecutiveNote { get; init; }
    public string? Objectives { get; init; }
    public string? LimitationsNote { get; init; }
    public string? Conclusion { get; init; }

    public static ReportCustomization For(ReportTemplate template, string title) => new()
    {
        Title = title,
        Sections = ReportCatalog.DefaultSections(template),
        IncludeUnverified = template is not ReportTemplate.Executive,
        Evidence = template is ReportTemplate.Remediation or ReportTemplate.Technical ? EvidenceDetail.Excerpt : EvidenceDetail.Summary,
    };
}

// ------------------------------------------------------------------ isi laporan beku (format-netral)

public enum BlockKind
{
    Heading,
    Paragraph,
    Bullets,
    KeyValues,
    Table,
    Callout,
    Code,
}

public sealed record ReportPair(string Key, string Value);

public sealed record ReportTable(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<double>? Widths = null);

/// <summary>
/// Satu blok isi. <see cref="Tone"/>: <c>ai</c> (keluaran AI, bukan bukti), <c>unverified</c> (belum divalidasi
/// manusia), <c>validated</c>, <c>warning</c>, <c>info</c>.
/// </summary>
public sealed record ReportBlock(
    BlockKind Kind,
    string? Text = null,
    int Level = 0,
    string? Tone = null,
    IReadOnlyList<string>? Items = null,
    IReadOnlyList<ReportPair>? Pairs = null,
    ReportTable? Table = null);

public sealed record ReportSectionContent(ReportSection Section, int Number, string Title, IReadOnlyList<ReportBlock> Blocks);

public sealed record ReportMeta(
    string ReportId,
    int Version,
    ReportTemplate Template,
    string Title,
    string ProjectName,
    string? AssetOwner,
    string? Organization,
    string? PreparedBy,
    string Classification,
    string? AssessmentName,
    DateOnly? PeriodStart,
    DateOnly? PeriodEnd,
    DateTimeOffset GeneratedAt,
    string GeneratorVersion);

/// <summary>Baris tabel temuan untuk JSON/CSV; sama dengan isi bagian rincian.</summary>
public sealed record ReportFindingRow(
    string Key,
    string Title,
    ReportFindingGroup Group,
    string GroupLabel,
    Severity Severity,
    ValidationStatus Validation,
    string ValidationLabel,
    string? Cwe,
    string? Location,
    string? Asset,
    string Tools,
    DateTimeOffset FirstSeen,
    string? DecisionReason,
    DateTimeOffset? DecidedAt,
    int EvidenceCount,
    string? AiHypothesis,
    string? AiModel,
    int? PriorityRank,
    double? PriorityScore,
    string? RemediationStatus,
    DateOnly? RemediationDue);

public sealed record ReportCounts(int Validated, int Rejected, int Unverified, int Total);

public sealed record ReportDocument(
    int SchemaVersion,
    ReportMeta Meta,
    ReportCounts Counts,
    IReadOnlyList<ReportSectionContent> Sections,
    IReadOnlyList<ReportFindingRow> Findings,
    IReadOnlyList<string> RedactionsApplied);

// ------------------------------------------------------------------ data sumber

public sealed record ReportProject(string Id, string Name, string? AssetOwner, string? Purpose);

public sealed record ReportAuthorization(string Grantor, string? DocumentSha256, DateOnly ValidFrom, DateOnly ValidUntil, DateTimeOffset? RevokedAt);

public sealed record ReportAsset(string Id, string Name, string Type, string? Locator, int? Criticality, bool HasImports);

public sealed record ReportScopeRule(string Type, string PatternKind, string Pattern, string? AssetName);

public sealed record ReportAssessment(string Id, string Name, string Domain, string? Purpose, bool IsVerification, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt);

public sealed record ReportToolRun(string Tool, string? ToolVersion, string Format, string? ParserVersion, string? EngineVersion, string AssessmentName, DateTimeOffset ImportedAt, int RawCount, int InScope);

public sealed record ReportEvidence(string Id, string Type, string Origin, string? Summary, string? Sha256, string? MediaType, bool IsSensitive, string Integrity, string? TextContent, bool IsCode);

public sealed record ReportDecision(string Id, ValidationStatus Status, string Reason, string DecidedBy, DateTimeOffset DecidedAt, bool AiSeen);

public sealed record ReportAiAnalysis(
    string Id,
    string Kind,
    string? Label,
    string? Summary,
    IReadOnlyList<string> AiRemediation,
    string ModelName,
    string Provider,
    bool Remote,
    bool DataLeftDevice,
    string? PromptVersion,
    string? KbSnapshot,
    DateTimeOffset CreatedAt,
    string? ReviewVerdict);

public sealed record ReportKbReference(string Title, string SourceId, string Version, string License, string Uri);

public sealed record ReportPriority(int Rank, double Score, double? TechnicalSeverity);

public sealed record ReportRanking(string Method, string MethodVersion, string Weighting, bool UseAi, DateTimeOffset CreatedAt, double? MinKendallTau, IReadOnlyDictionary<string, ReportPriority> ByFinding);

public sealed record ReportRemediation(string Title, RemediationStatus Status, RemediationPriority Priority, string? Assignee, DateOnly? Due, int Progress, IReadOnlyList<string> FindingIds);

public sealed record ReportFinding(
    string Id,
    string Key,
    string Title,
    string? Description,
    Severity Severity,
    string FindingType,
    IReadOnlyList<int> Cwes,
    string? Location,
    string? Asset,
    IReadOnlyList<string> Tools,
    string? AssessmentId,
    DateTimeOffset FirstSeen,
    ValidationStatus Validation,
    IReadOnlyList<ReportDecision> Decisions,
    IReadOnlyList<ReportEvidence> Evidence,
    ReportAiAnalysis? Ai,
    IReadOnlyList<ReportKbReference> AiReferences);

public sealed record ReportSourceData(
    ReportProject Project,
    IReadOnlyList<ReportAuthorization> Authorizations,
    IReadOnlyList<ReportAsset> Assets,
    IReadOnlyList<ReportScopeRule> Scope,
    IReadOnlyList<ReportAssessment> Assessments,
    IReadOnlyList<ReportToolRun> Tools,
    IReadOnlyList<ReportFinding> Findings,
    ReportRanking? Ranking,
    IReadOnlyList<ReportRemediation> Remediation,
    IReadOnlyList<string> LocalRoots);

// ------------------------------------------------------------------ laporan tersimpan

public sealed record ReportSummary(string Id, string ProjectId, string ProjectName, ReportTemplate Template, string Title, DateTimeOffset CreatedAt, int Versions, DateTimeOffset? LastGeneratedAt);

public sealed record ReportVersionView(string Id, string ReportId, int VersionNo, string ContentSha256, int FindingCount, string GeneratedBy, DateTimeOffset GeneratedAt, ReportCustomization Customization);

public sealed record ReportExportView(string Id, string VersionId, int VersionNo, ReportFormat Format, string? FilePath, string? FileSha256, long? SizeBytes, string ExportedBy, DateTimeOffset ExportedAt);

public sealed record ReportItem(string FindingId, ReportFindingGroup Group, string? DecisionId, string? AiAnalysisId);

public sealed record NewReportVersion(string Id, string ReportId, int VersionNo, string CustomizationJson, string ContentJson, string ContentSha256, IReadOnlyList<ReportItem> Items, DateTimeOffset GeneratedAt);

public sealed record NewReportExport(string Id, string VersionId, string ProjectId, ReportFormat Format, string FilePath, string FileSha256, long SizeBytes, string RedactionJson, DateTimeOffset ExportedAt);

public interface IReportRepository
{
    Task<IReadOnlyList<ReportSummary>> ListAsync(string? projectId, CancellationToken cancellationToken = default);

    Task<ReportSummary?> GetAsync(string reportId, CancellationToken cancellationToken = default);

    Task CreateAsync(string id, string projectId, string? assessmentId, ReportTemplate template, string title, DateTimeOffset at, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportVersionView>> VersionsAsync(string reportId, CancellationToken cancellationToken = default);

    Task<(ReportVersionView Version, string ContentJson, string ProjectId)?> GetVersionAsync(string versionId, CancellationToken cancellationToken = default);

    Task AddVersionAsync(NewReportVersion version, string projectId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportExportView>> ExportsAsync(string reportId, CancellationToken cancellationToken = default);

    Task AddExportAsync(NewReportExport export, CancellationToken cancellationToken = default);
}

public interface IReportDataSource
{
    Task<ReportSourceData> LoadAsync(string projectId, string? assessmentId, CancellationToken cancellationToken = default);
}

/// <summary>Satu format ekspor. Renderer hanya menerjemahkan isi beku; tidak membaca basis data.</summary>
public interface IReportRenderer
{
    ReportFormat Format { get; }

    byte[] Render(ReportDocument document, string contentSha256);
}

/// <summary>Tempat berkas ekspor di workspace.</summary>
public interface IReportFileStore
{
    /// <summary>Menulis berkas ekspor; mengembalikan path relatif terhadap workspace.</summary>
    Task<string> WriteAsync(string reportId, int versionNo, string fileName, byte[] content, CancellationToken cancellationToken = default);

    /// <summary>Path absolut berkas ekspor untuk dibuka atau disalin pengguna.</summary>
    string Resolve(string relativePath);
}
