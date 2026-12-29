using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Authorizations;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Application.Persistence;

/// <summary>
/// Repositori menulis entri audit di transaksi yang sama dengan perubahan datanya,
/// sehingga tidak ada perubahan tanpa jejak.
/// </summary>
public interface IProjectRepository
{
    Task<IReadOnlyList<ProjectSummary>> ListAsync(ProjectFilter filter, CancellationToken cancellationToken = default);

    Task<Project?> GetAsync(string projectId, CancellationToken cancellationToken = default);

    /// <summary>Menyimpan proyek, otorisasi pertama, dan aset pertama (opsional) dalam satu transaksi.</summary>
    Task CreateAsync(Project project, AssessmentAuthorization authorization, Asset? firstAsset, CancellationToken cancellationToken = default);

    Task UpdateAsync(Project project, CancellationToken cancellationToken = default);

    /// <summary>Mengaktifkan kembali proyek terarsip dan mencatat <c>project.reactivated</c> di audit.</summary>
    Task ReactivateAsync(Project project, CancellationToken cancellationToken = default);

    /// <summary>Jumlah data yang ikut terhapus bila seluruh proyek dihapus (tanpa penghalang; selalu boleh).</summary>
    Task<ProjectDeletionPreview> PreviewDeletionAsync(string projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Menghapus proyek beserta seluruh asesmen, temuan, impor, pemindaian, aset, cakupan, otorisasi, remediasi, dan
    /// laporannya dalam satu transaksi purge, lalu mencatat <c>project.deleted</c> di audit (jejak audit tetap ada).
    /// </summary>
    Task<ProjectDeletionResult> DeleteAsync(string projectId, CancellationToken cancellationToken = default);
}

public sealed record ProjectDeletionPreview(string ProjectId, string Name, int AssessmentCount, int FindingCount, int SourceCount, int ScanRunCount);

/// <summary>Berkas di workspace yang tidak lagi dirujuk setelah proyek dihapus (path relatif workspace).</summary>
public sealed record ProjectDeletionResult(ProjectDeletionPreview Deleted, IReadOnlyList<string> UnreferencedFiles, IReadOnlyList<string> ScanFolders);

public enum ProjectFilter
{
    All,
    Active,
    Archived,
}

public interface IAuthorizationRepository
{
    Task<IReadOnlyList<AssessmentAuthorization>> ListByProjectAsync(string projectId, CancellationToken cancellationToken = default);

    Task<AssessmentAuthorization?> GetAsync(string authorizationId, CancellationToken cancellationToken = default);

    Task AddAsync(AssessmentAuthorization authorization, CancellationToken cancellationToken = default);

    Task RevokeAsync(AssessmentAuthorization authorization, CancellationToken cancellationToken = default);
}

public interface IAssetRepository
{
    Task<IReadOnlyList<Asset>> ListByProjectAsync(string projectId, CancellationToken cancellationToken = default);

    Task<Asset?> GetAsync(string assetId, CancellationToken cancellationToken = default);

    Task AddAsync(Asset asset, CancellationToken cancellationToken = default);

    Task RemoveAsync(Asset asset, CancellationToken cancellationToken = default);
}

public interface IScopeRuleRepository
{
    Task<IReadOnlyList<ScopeRule>> ListByProjectAsync(string projectId, CancellationToken cancellationToken = default);

    /// <summary>Aturan cakupan yang ditautkan ke asesmen (assessment_scope_links).</summary>
    Task<IReadOnlyList<ScopeRule>> ListForAssessmentAsync(string assessmentId, CancellationToken cancellationToken = default);

    Task AddAsync(ScopeRule rule, CancellationToken cancellationToken = default);

    Task RemoveAsync(ScopeRule rule, CancellationToken cancellationToken = default);
}

public interface IAssessmentRepository
{
    Task<IReadOnlyList<AssessmentSummary>> ListAsync(string? projectId, CancellationToken cancellationToken = default);

    Task AddAsync(Assessment assessment, IReadOnlyCollection<string> scopeRuleIds, CancellationToken cancellationToken = default);

    Task<Assessment?> GetAsync(string assessmentId, CancellationToken cancellationToken = default);

    /// <summary>Jumlah data yang ikut terhapus dan alasan penolakan (kosong = boleh dihapus).</summary>
    Task<AssessmentDeletionPreview> PreviewDeletionAsync(string assessmentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Menghapus asesmen beserta impor, hasil mentah, temuan yang pertama muncul di asesmen ini, dan catatan pemindaian,
    /// dalam satu transaksi purge, lalu mencatat <c>assessment.deleted</c> di audit. Melempar
    /// <see cref="Domain.DomainRuleException"/> bila ada penghalang.
    /// </summary>
    Task<AssessmentDeletionResult> DeleteAsync(string assessmentId, CancellationToken cancellationToken = default);
}

public sealed record AssessmentDeletionPreview(string AssessmentId, string ProjectId, string Name, int SourceCount, int FindingCount, int ScanRunCount, IReadOnlyList<string> Blockers)
{
    public bool CanDelete => Blockers.Count == 0;
}

/// <summary>Berkas di workspace yang tidak lagi dirujuk setelah penghapusan (path relatif workspace).</summary>
public sealed record AssessmentDeletionResult(AssessmentDeletionPreview Deleted, IReadOnlyList<string> UnreferencedFiles, IReadOnlyList<string> ScanFolders);

public interface IFindingQueries
{
    Task<FindingPage> ListAsync(FindingQuery query, CancellationToken cancellationToken = default);

    Task<FindingDetail?> GetAsync(string findingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FindingGroup>> GroupAsync(FindingQuery query, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RawResultView>> RawResultsAsync(string findingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ValidationDecisionView>> DecisionsAsync(string findingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FindingHistoryEntry>> HistoryAsync(string findingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DuplicateCandidate>> DuplicateCandidatesAsync(string findingId, int limit, CancellationToken cancellationToken = default);

    /// <summary>Nama alat yang pernah melaporkan temuan di proyek (untuk filter).</summary>
    Task<IReadOnlyList<string>> ToolsAsync(string? projectId, CancellationToken cancellationToken = default);
}

/// <summary>Keputusan validasi baru yang sudah lolos aturan Domain.</summary>
public sealed record NewValidationDecision(
    string Id,
    string FindingId,
    string ProjectId,
    Domain.Findings.ValidationStatus From,
    Domain.Findings.HumanValidation Decision,
    string? SupersedesId,
    string? AiAnalysisSeenId = null);

/// <summary>Keadaan validasi terkini satu temuan.</summary>
public sealed record ValidationState(
    string FindingId,
    string ProjectId,
    bool ProjectActive,
    Domain.Findings.ValidationStatus Current,
    string? CurrentDecisionId,
    DateTimeOffset? CurrentDecidedAt,
    IReadOnlySet<string> EvidenceIds,
    IReadOnlySet<string> FailedIntegrityEvidenceIds,
    bool HasOpenRemediation = false);

public interface IValidationRepository
{
    Task<ValidationState?> GetStateAsync(string findingId, CancellationToken cancellationToken = default);

    /// <summary>Menyimpan keputusan (append-only), bukti yang dirujuk, dan entri audit dalam satu transaksi.</summary>
    Task AddAsync(NewValidationDecision decision, CancellationToken cancellationToken = default);
}

public interface IEvidenceRepository
{
    Task<IReadOnlyList<EvidenceItem>> ListAsync(EvidenceQuery query, CancellationToken cancellationToken = default);

    Task<EvidenceItem?> GetAsync(string evidenceId, CancellationToken cancellationToken = default);

    Task AddAsync(NewEvidence evidence, CancellationToken cancellationToken = default);

    Task SetIntegrityAsync(string evidenceId, Domain.Findings.IntegrityStatus status, CancellationToken cancellationToken = default);
}

public interface IDashboardQueries
{
    Task<DashboardSnapshot> GetAsync(string? projectId, DateOnly today, CancellationToken cancellationToken = default);
}

public interface ISearchQueries
{
    Task<IReadOnlyList<SearchResult>> SearchAsync(string text, int limit, CancellationToken cancellationToken = default);
}
