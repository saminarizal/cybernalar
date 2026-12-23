using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;

namespace CyberNalar.Application.Remediation;

public sealed record RemediationFindingView(string FindingId, string DisplayKey, string Title, Severity Severity, ValidationStatus Validation, int EvidenceCount);

public sealed record RemediationTaskView(
    string Id,
    string ProjectId,
    string ProjectName,
    string Title,
    string? Description,
    string? Assignee,
    RemediationPriority Priority,
    DateOnly? DueDate,
    RemediationStatus Status,
    int ProgressPercent,
    DateOnly? RiskReviewDue,
    string? ResolvedVerificationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ClosedAt,
    IReadOnlyList<RemediationFindingView> Findings);

public sealed record RemediationHistoryEntry(string Id, RemediationStatus? From, RemediationStatus To, string Reason, string? VerificationId, string ChangedBy, DateTimeOffset ChangedAt);

public sealed record RemediationNoteView(string Id, string Kind, string Body, int? ProgressPercent, string Author, DateTimeOffset CreatedAt);

public sealed record RemediationEvidenceView(string FindingId, string FindingKey, string EvidenceId, string? Summary);

public sealed record RemediationVerificationView(string Id, VerificationOutcome Outcome, string Statement, string ApprovedBy, DateTimeOffset ApprovedAt, IReadOnlyList<RemediationEvidenceView> Evidence);

public sealed record RemediationDetail(
    RemediationTaskView Task,
    IReadOnlyList<RemediationHistoryEntry> History,
    IReadOnlyList<RemediationNoteView> Notes,
    IReadOnlyList<RemediationVerificationView> Verifications);

public sealed record NewRemediationTask(
    string ProjectId,
    string Title,
    string? Description,
    string? Assignee,
    RemediationPriority Priority,
    DateOnly? DueDate,
    IReadOnlyCollection<string> FindingIds);

public sealed record RemediationDetailsUpdate(string TaskId, string Title, string? Description, string? Assignee, RemediationPriority Priority, DateOnly? DueDate);

public sealed record RemediationStatusChange(string TaskId, RemediationStatus To, string Reason, DateOnly? RiskReviewOn = null, string? RiskOwner = null);

/// <param name="EvidenceByFinding">Bukti verifikasi (milik temuan) per temuan terkait.</param>
public sealed record RemediationVerificationCommand(string TaskId, VerificationOutcome Outcome, string Statement, IReadOnlyDictionary<string, IReadOnlyCollection<string>> EvidenceByFinding);

/// <summary>Satu temuan yang dapat dikaitkan (sudah diputuskan manusia sebagai masalah nyata).</summary>
public sealed record LinkableFinding(string FindingId, string DisplayKey, string Title, Severity Severity, ValidationStatus Validation, bool AlreadyLinked);

/// <summary>State item remediasi untuk aturan Domain.</summary>
public sealed record RemediationState(string TaskId, string ProjectId, bool ProjectActive, string Title, RemediationStatus Status, int ProgressPercent, string? Assignee, IReadOnlyList<RemediationFindingView> Findings);

public interface IRemediationRepository
{
    Task<IReadOnlyList<RemediationTaskView>> ListAsync(string? projectId, CancellationToken cancellationToken = default);

    Task<RemediationDetail?> GetAsync(string taskId, CancellationToken cancellationToken = default);

    Task<RemediationState?> GetStateAsync(string taskId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LinkableFinding>> LinkableFindingsAsync(string projectId, string? taskId, CancellationToken cancellationToken = default);

    /// <summary>Validasi terkini dan proyek dari temuan yang diminta (untuk pemeriksaan sebelum dikaitkan).</summary>
    Task<IReadOnlyDictionary<string, (string ProjectId, ValidationStatus Status)>> FindingStatesAsync(IReadOnlyCollection<string> findingIds, CancellationToken cancellationToken = default);

    /// <summary>Bukti keputusan Terkonfirmasi terakhir suatu temuan (dipakai saat dibuka kembali).</summary>
    Task<IReadOnlyList<string>> LastConfirmationEvidenceAsync(string findingId, CancellationToken cancellationToken = default);

    Task CreateAsync(string id, NewRemediationTask task, DateTimeOffset at, CancellationToken cancellationToken = default);

    Task UpdateDetailsAsync(RemediationDetailsUpdate update, string projectId, DateTimeOffset at, CancellationToken cancellationToken = default);

    Task LinkAsync(string taskId, string projectId, IReadOnlyCollection<string> findingIds, DateTimeOffset at, CancellationToken cancellationToken = default);

    Task UnlinkAsync(string taskId, string projectId, string findingId, DateTimeOffset at, CancellationToken cancellationToken = default);

    Task ChangeStatusAsync(string historyId, RemediationState state, RemediationStatusChange change, int progressPercent, DateTimeOffset at, CancellationToken cancellationToken = default);

    Task AddNoteAsync(string noteId, RemediationState state, string kind, string body, int? progressPercent, DateTimeOffset at, CancellationToken cancellationToken = default);

    /// <summary>Menyimpan verifikasi, buktinya, dan perubahan status (Terselesaikan bila disetujui, Dikerjakan bila ditolak) dalam satu transaksi.</summary>
    Task AddVerificationAsync(string verificationId, string historyId, RemediationState state, RemediationVerificationCommand command, DateTimeOffset at, CancellationToken cancellationToken = default);
}
