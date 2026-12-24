using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>Keputusan validasi manusia: append-only (pemicu skema), dengan bukti dan audit di transaksi yang sama.</summary>
public sealed class ValidationRepository(WorkspaceDatabase db, IClock clock) : IValidationRepository
{
    public Task<ValidationState?> GetStateAsync(string findingId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command("""
                SELECT f.id, f.project_id, p.status, v.status, v.decision_id, v.decided_at
                FROM findings f JOIN projects p ON p.id = f.project_id JOIN v_finding_current_validation v ON v.finding_id = f.id
                WHERE f.id = $id
                """).With("$id", findingId);
            var row = (await cmd.ReadAllAsync(r => (Id: r.GetString(0), Project: r.GetString(1), Active: r.GetString(2) == "active",
                Status: DbValues.ParseEnum<ValidationStatus>(r.GetString(3)), Decision: r.GetNullableString(4),
                At: r.IsDBNull(5) ? (DateTimeOffset?)null : DbValues.ParseTime(r.GetString(5))), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (row.Id is null)
            {
                return null;
            }
            await using var ev = c.Command("SELECT id, integrity_status FROM finding_evidence WHERE finding_id = $id").With("$id", findingId);
            var rows = await ev.ReadAllAsync(r => (Id: r.GetString(0), Failed: r.GetString(1) == "failed"), cancellationToken).ConfigureAwait(false);
            var evidence = rows.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            var failed = rows.Where(e => e.Failed).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
            await using var open = c.Command("""
                SELECT EXISTS (SELECT 1 FROM remediation_task_findings rtf JOIN remediation_tasks t ON t.id = rtf.task_id
                               WHERE rtf.finding_id = $id AND t.status NOT IN ('resolved', 'accepted_risk'))
                """).With("$id", findingId);
            var hasOpen = await open.ScalarLongAsync(cancellationToken).ConfigureAwait(false) == 1;
            return new ValidationState(row.Id, row.Project, row.Active, row.Status, row.Decision, row.At, evidence, failed, hasOpen);
        }, cancellationToken);

    public Task AddAsync(NewValidationDecision decision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        var d = decision.Decision;
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                INSERT INTO validation_decisions (id, finding_id, status, reason, decided_by, decided_at, supersedes_id, review_due_at, decision_owner, duplicate_of_finding_id, ai_analysis_seen_id)
                VALUES ($id, $f, $s, $r, $u, $at, $sup, $rev, $owner, $dup, (SELECT id FROM ai_analyses WHERE id = $seen AND finding_id = $f))
                """, tx)
                .With("$id", decision.Id).With("$f", decision.FindingId).With("$s", DbValues.Enum(d.Status)).With("$r", d.Reason).With("$u", db.OperatorUserId)
                .With("$at", DbValues.Time(d.ValidatedAt)).With("$sup", decision.SupersedesId).With("$rev", d.ReviewOn is { } date ? DbValues.Date(date) : null)
                .With("$owner", d.DecisionOwner).With("$dup", d.DuplicateOfFindingId).With("$seen", decision.AiAnalysisSeenId))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            foreach (var evidenceId in d.EvidenceIds)
            {
                await using var link = c.Command("INSERT INTO validation_evidence (decision_id, evidence_id) VALUES ($d, $e)", tx).With("$d", decision.Id).With("$e", evidenceId);
                await link.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject
            {
                ["decision_id"] = decision.Id,
                ["from"] = DbValues.Enum(decision.From),
                ["to"] = DbValues.Enum(d.Status),
                ["evidence_count"] = d.EvidenceIds.Count,
                ["duplicate_of"] = d.DuplicateOfFindingId,
                ["review_due_at"] = d.ReviewOn is { } r ? DbValues.Date(r) : null,
                ["ai_analysis_seen"] = decision.AiAnalysisSeenId is not null,
            };
            await db.AuditAsync(c, tx, clock, "validation.decided", "finding", decision.FindingId, decision.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }
}
