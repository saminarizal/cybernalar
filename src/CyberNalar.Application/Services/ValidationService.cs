using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Application.Services;

/// <param name="EvidenceIds">Bukti tersimpan milik temuan ini yang mendasari keputusan.</param>
/// <param name="AiAnalysisSeenId">Analisis AI yang terlihat saat memutuskan (studi bias otomasi); hanya dicatat, tidak memengaruhi status.</param>
public sealed record ValidationCommand(
    string FindingId,
    ValidationStatus Status,
    string Reason,
    IReadOnlyCollection<string> EvidenceIds,
    string? DuplicateOfFindingId = null,
    string? DecisionOwner = null,
    DateOnly? ReviewOn = null,
    string? AiAnalysisSeenId = null,
    bool ViaRemediation = false);

/// <summary>
/// Validasi manusia (ADR-0004, ADR-0019 §6). Setiap keputusan wajib berjustifikasi, disimpan append-only,
/// dan tercatat di audit berantai hash. Hasil alat dan hipotesis AI tidak pernah menulis status ini.
/// </summary>
public sealed class ValidationService(IValidationRepository validations, IFindingQueries findings, IClock clock, IDataChangeNotifier changes)
{
    /// <summary>Nama validator untuk aturan Domain; yang disimpan adalah ID operator workspace.</summary>
    private const string LocalAnalyst = "analyst";

    public async Task<ValidationDecisionView> DecideAsync(ValidationCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var state = await validations.GetStateAsync(command.FindingId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Finding not found.");
        if (!state.ProjectActive)
        {
            throw new DomainRuleException("Archived projects are read-only.");
        }
        var unknown = command.EvidenceIds.Where(e => !state.EvidenceIds.Contains(e)).ToList();
        if (unknown.Count > 0)
        {
            throw new DomainRuleException("The referenced evidence does not belong to this finding.");
        }
        // DEF-QA-02: bukti yang verifikasi hash terakhirnya gagal tidak boleh menjadi dasar keputusan apa pun.
        if (command.EvidenceIds.Any(state.FailedIntegrityEvidenceIds.Contains))
        {
            throw new DomainRuleException("Evidence that failed its integrity check cannot back a decision. Attach the original file again and verify it, or choose other evidence.");
        }
        // Waktu disimpan dengan presisi milidetik dan keputusan terakhir dipilih menurut waktu. Dua keputusan dalam
        // milidetik yang sama akan seri dan urutannya bergantung pada bagian acak UUIDv7, sehingga keputusan baru
        // selalu diberi waktu minimal 1 ms setelah keputusan sebelumnya.
        var now = clock.UtcNow;
        if (state.CurrentDecidedAt is { } last && now < last.AddMilliseconds(1))
        {
            now = last.AddMilliseconds(1);
        }
        var decision = HumanValidation.Create(command.Status, command.Reason, LocalAnalyst, now, command.EvidenceIds,
            command.DecisionOwner, command.ReviewOn, command.DuplicateOfFindingId, command.FindingId);
        ValidationPolicy.EnsureTransition(state.Current, decision.Status);
        // DEF-QA-11: temuan dengan item remediasi yang belum selesai diverifikasi lewat item itu, agar keduanya selaras.
        if (decision.Status == ValidationStatus.FixedVerified && state.HasOpenRemediation && !command.ViaRemediation)
        {
            throw new DomainRuleException("This finding is linked to an open remediation item. Verify the fix on that item in Remediation so the item and the finding stay in step.");
        }
        if (decision.DuplicateOfFindingId is { } primaryId)
        {
            var primary = await validations.GetStateAsync(primaryId, cancellationToken).ConfigureAwait(false);
            if (primary is null || primary.ProjectId != state.ProjectId)
            {
                throw new DomainRuleException("The primary finding must be in the same project.");
            }
            if (primary.Current == ValidationStatus.Duplicate)
            {
                throw new DomainRuleException("The primary finding is itself a Duplicate; choose its primary finding.");
            }
        }
        var id = Guid.CreateVersion7().ToString();
        await validations.AddAsync(new NewValidationDecision(id, state.FindingId, state.ProjectId, state.Current, decision, state.CurrentDecisionId, command.AiAnalysisSeenId), cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("finding", state.ProjectId));
        var history = await findings.DecisionsAsync(state.FindingId, cancellationToken).ConfigureAwait(false);
        return history.First(d => d.Id == id);
    }
}
