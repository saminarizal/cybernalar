using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;

namespace CyberNalar.Application.Remediation;

/// <summary>
/// Manajemen remediasi (ADR-0024). Item hanya dikaitkan ke temuan yang sudah diputuskan manusia sebagai masalah
/// nyata. Status Terselesaikan hanya lewat verifikasi berbukti yang disetujui analis; persetujuan itu juga mencatat
/// keputusan validasi "Fix verified" untuk setiap temuan terkait, dengan bukti yang sama. Risiko diterima
/// dan pembukaan kembali juga dicatat sebagai keputusan validasi agar status temuan dan item tetap selaras.
/// </summary>
public sealed class RemediationService(IRemediationRepository repository, ValidationService validation, IClock clock, IDataChangeNotifier changes)
{
    public Task<IReadOnlyList<RemediationTaskView>> ListAsync(string? projectId, CancellationToken cancellationToken = default) =>
        repository.ListAsync(projectId, cancellationToken);

    public async Task<RemediationDetail> GetAsync(string taskId, CancellationToken cancellationToken = default) =>
        await repository.GetAsync(taskId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Remediation item not found.");

    public Task<IReadOnlyList<LinkableFinding>> LinkableFindingsAsync(string projectId, string? taskId = null, CancellationToken cancellationToken = default) =>
        repository.LinkableFindingsAsync(projectId, taskId, cancellationToken);

    public async Task<RemediationDetail> CreateAsync(NewRemediationTask command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        RemediationWorkflow.EnsureTitle(command.Title);
        if (command.FindingIds.Count == 0)
        {
            throw new DomainRuleException("Choose at least one validated finding.");
        }
        await EnsureLinkableAsync(command.ProjectId, command.FindingIds, cancellationToken).ConfigureAwait(false);
        var id = Guid.CreateVersion7().ToString();
        await repository.CreateAsync(id, command with { Title = command.Title.Trim(), Description = Clean(command.Description), Assignee = Clean(command.Assignee) },
            clock.UtcNow, cancellationToken).ConfigureAwait(false);
        Publish(command.ProjectId);
        return await GetAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RemediationDetail> UpdateDetailsAsync(RemediationDetailsUpdate update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        var state = await StateAsync(update.TaskId, cancellationToken).ConfigureAwait(false);
        RemediationWorkflow.EnsureTitle(update.Title);
        await repository.UpdateDetailsAsync(update with { Title = update.Title.Trim(), Description = Clean(update.Description), Assignee = Clean(update.Assignee) },
            state.ProjectId, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        Publish(state.ProjectId);
        return await GetAsync(update.TaskId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RemediationDetail> LinkAsync(string taskId, IReadOnlyCollection<string> findingIds, CancellationToken cancellationToken = default)
    {
        var state = await StateAsync(taskId, cancellationToken).ConfigureAwait(false);
        if (RemediationWorkflow.IsClosed(state.Status))
        {
            throw new DomainRuleException("The findings of a closed item cannot be changed; reopen it first.");
        }
        var add = findingIds.Except(state.Findings.Select(f => f.FindingId)).ToList();
        if (add.Count == 0)
        {
            return await GetAsync(taskId, cancellationToken).ConfigureAwait(false);
        }
        await EnsureLinkableAsync(state.ProjectId, add, cancellationToken).ConfigureAwait(false);
        await repository.LinkAsync(taskId, state.ProjectId, add, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        Publish(state.ProjectId);
        return await GetAsync(taskId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RemediationDetail> UnlinkAsync(string taskId, string findingId, CancellationToken cancellationToken = default)
    {
        var state = await StateAsync(taskId, cancellationToken).ConfigureAwait(false);
        if (RemediationWorkflow.IsClosed(state.Status) || state.Status == RemediationStatus.PendingVerification)
        {
            throw new DomainRuleException("Findings cannot be removed while the item is pending verification or closed.");
        }
        if (state.Findings.Count <= 1)
        {
            throw new DomainRuleException("A remediation item must stay linked to at least one finding.");
        }
        await repository.UnlinkAsync(taskId, state.ProjectId, findingId, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        Publish(state.ProjectId);
        return await GetAsync(taskId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RemediationDetail> AddNoteAsync(string taskId, string body, int? progressPercent, CancellationToken cancellationToken = default)
    {
        var state = await StateAsync(taskId, cancellationToken).ConfigureAwait(false);
        if ((body?.Trim().Length ?? 0) < RemediationWorkflow.MinimalReasonLength)
        {
            throw new DomainRuleException($"A note must be at least {RemediationWorkflow.MinimalReasonLength} characters.");
        }
        if (progressPercent is { } p)
        {
            RemediationWorkflow.EnsureProgress(p);
            if (RemediationWorkflow.IsClosed(state.Status))
            {
                throw new DomainRuleException("The progress of a closed item cannot be changed.");
            }
            if (p > RemediationWorkflow.MaxProgressBeforeResolution)
            {
                throw new DomainRuleException("Progress reaches 100% only after verification is approved.");
            }
        }
        await repository.AddNoteAsync(Guid.CreateVersion7().ToString(), state, progressPercent is null ? "note" : "progress", body!.Trim(), progressPercent,
            clock.UtcNow, cancellationToken).ConfigureAwait(false);
        Publish(state.ProjectId);
        return await GetAsync(taskId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RemediationDetail> ChangeStatusAsync(RemediationStatusChange change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        var state = await StateAsync(change.TaskId, cancellationToken).ConfigureAwait(false);
        RemediationWorkflow.EnsureManualTransition(state.Status, change.To, change.Reason, change.RiskReviewOn, change.RiskOwner ?? state.Assignee, clock.Today);
        var reason = change.Reason.Trim();
        if (change.To == RemediationStatus.AcceptedRisk)
        {
            // Temuan yang terkonfirmasi ikut dicatat sebagai risiko diterima, dengan pemilik dan tanggal tinjau yang sama.
            foreach (var f in state.Findings.Where(f => f.Validation == ValidationStatus.Confirmed))
            {
                await validation.DecideAsync(new ValidationCommand(f.FindingId, ValidationStatus.RiskAccepted,
                    $"Risk accepted through remediation item \"{state.Title}\": {reason}", [], DecisionOwner: change.RiskOwner ?? state.Assignee,
                    ReviewOn: change.RiskReviewOn), cancellationToken).ConfigureAwait(false);
            }
        }
        else if (change.To == RemediationStatus.Reopened)
        {
            // Perbaikan/risiko yang dibatalkan: temuan kembali terkonfirmasi dengan bukti konfirmasi sebelumnya.
            foreach (var f in state.Findings.Where(f => f.Validation is ValidationStatus.FixedVerified or ValidationStatus.RiskAccepted))
            {
                // Bukti yang kini gagal verifikasi hash tidak dipakai lagi (DEF-QA-02); tanpa bukti tersisa, temuan kembali ditinjau.
                var evidence = await repository.LastConfirmationEvidenceAsync(f.FindingId, cancellationToken).ConfigureAwait(false);
                var command = evidence.Count > 0
                    ? new ValidationCommand(f.FindingId, ValidationStatus.Confirmed, $"Remediation item \"{state.Title}\" reopened: {reason}", evidence)
                    : new ValidationCommand(f.FindingId, ValidationStatus.UnderReview, $"Remediation item \"{state.Title}\" reopened: {reason}", []);
                await validation.DecideAsync(command, cancellationToken).ConfigureAwait(false);
            }
        }
        var progress = change.To == RemediationStatus.Reopened ? 0 : state.ProgressPercent;
        await repository.ChangeStatusAsync(Guid.CreateVersion7().ToString(), state, change with { Reason = reason }, progress, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        Publish(state.ProjectId);
        return await GetAsync(change.TaskId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Persetujuan manusia atas bukti verifikasi. Bila disetujui: setiap temuan terkait yang belum
    /// "Fix verified" mendapat keputusan validasi itu dengan buktinya, lalu item menjadi Terselesaikan.
    /// Bila ditolak: item kembali Dikerjakan. Langkah validasi idempoten sehingga aman diulang bila terputus.
    /// </summary>
    public async Task<RemediationDetail> VerifyAsync(RemediationVerificationCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var state = await StateAsync(command.TaskId, cancellationToken).ConfigureAwait(false);
        var linked = state.Findings.Select(f => f.FindingId).ToList();
        var evidence = command.EvidenceByFinding
            .Where(kv => linked.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => (IReadOnlyCollection<string>)kv.Value.Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        RemediationWorkflow.EnsureVerification(state.Status, command.Outcome, command.Statement, linked, evidence);
        var statement = command.Statement.Trim();
        if (command.Outcome == VerificationOutcome.Approved)
        {
            foreach (var f in state.Findings.Where(f => f.Validation != ValidationStatus.FixedVerified))
            {
                await validation.DecideAsync(new ValidationCommand(f.FindingId, ValidationStatus.FixedVerified,
                    $"Fix verified through remediation item \"{state.Title}\": {statement}", evidence[f.FindingId], ViaRemediation: true), cancellationToken).ConfigureAwait(false);
            }
        }
        await repository.AddVerificationAsync(Guid.CreateVersion7().ToString(), Guid.CreateVersion7().ToString(), state,
            command with { Statement = statement, EvidenceByFinding = command.Outcome == VerificationOutcome.Approved ? evidence : new Dictionary<string, IReadOnlyCollection<string>>() },
            clock.UtcNow, cancellationToken).ConfigureAwait(false);
        Publish(state.ProjectId);
        return await GetAsync(command.TaskId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RemediationState> StateAsync(string taskId, CancellationToken cancellationToken)
    {
        var state = await repository.GetStateAsync(taskId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Remediation item not found.");
        if (!state.ProjectActive)
        {
            throw new DomainRuleException("Archived projects are read-only.");
        }
        return state;
    }

    private async Task EnsureLinkableAsync(string projectId, IReadOnlyCollection<string> findingIds, CancellationToken cancellationToken)
    {
        var states = await repository.FindingStatesAsync(findingIds, cancellationToken).ConfigureAwait(false);
        foreach (var id in findingIds)
        {
            if (!states.TryGetValue(id, out var s) || s.ProjectId != projectId)
            {
                throw new DomainRuleException("Findings must come from the same project.");
            }
            if (!RemediationWorkflow.CanLink(s.Status))
            {
                throw new DomainRuleException($"Only findings validated by a human (confirmed or accepted risk) can be remediated; current status: {ValidationPolicy.Label(s.Status)}.");
            }
        }
    }

    private void Publish(string projectId) => changes.Publish(new DataChange("remediation", projectId));

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
