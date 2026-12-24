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
}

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
}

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
