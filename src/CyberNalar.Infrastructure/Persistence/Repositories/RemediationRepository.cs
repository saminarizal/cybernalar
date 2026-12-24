using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Remediation;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>
/// Item remediasi. Baris item menyimpan keadaan kini; riwayat status, catatan, dan verifikasi append-only (pemicu
/// skema 0004). Setiap perubahan diaudit di transaksi yang sama.
/// </summary>
public sealed class RemediationRepository(WorkspaceDatabase db, IClock clock) : IRemediationRepository
{
    private const string TaskColumns = """
        t.id, t.project_id, p.name, t.title, t.description, t.assignee, t.priority, t.due_date, t.status, t.progress_percent,
        t.risk_review_due, t.resolved_verification_id, t.created_at, t.updated_at, t.closed_at
        """;

    public Task<IReadOnlyList<RemediationTaskView>> ListAsync(string? projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<RemediationTaskView>>(async c =>
        {
            await using var cmd = c.Command($"""
                SELECT {TaskColumns} FROM remediation_tasks t JOIN projects p ON p.id = t.project_id
                WHERE $p IS NULL OR t.project_id = $p
                ORDER BY CASE t.priority WHEN 'critical' THEN 0 WHEN 'high' THEN 1 WHEN 'medium' THEN 2 ELSE 3 END, t.due_date IS NULL, t.due_date, t.created_at
                """).With("$p", projectId);
            var rows = await cmd.ReadAllAsync(MapTask, cancellationToken).ConfigureAwait(false);
            var findings = await FindingsByTaskAsync(c, rows.Select(r => r.Id).ToList(), cancellationToken).ConfigureAwait(false);
            return rows.Select(r => r with { Findings = findings.GetValueOrDefault(r.Id) ?? [] }).ToList();
        }, cancellationToken);

    public Task<RemediationDetail?> GetAsync(string taskId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<RemediationDetail?>(async c =>
        {
            await using var cmd = c.Command($"SELECT {TaskColumns} FROM remediation_tasks t JOIN projects p ON p.id = t.project_id WHERE t.id = $id").With("$id", taskId);
            var task = (await cmd.ReadAllAsync(MapTask, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (task is null)
            {
                return null;
            }
            var findings = await FindingsByTaskAsync(c, [taskId], cancellationToken).ConfigureAwait(false);
            task = task with { Findings = findings.GetValueOrDefault(taskId) ?? [] };

            await using var h = c.Command("""
                SELECT h.id, h.from_status, h.to_status, h.reason, h.verification_id, u.display_name, h.changed_at
                FROM remediation_status_history h JOIN users u ON u.id = h.changed_by WHERE h.task_id = $id ORDER BY h.changed_at, h.rowid
                """).With("$id", taskId);
            var history = await h.ReadAllAsync(r => new RemediationHistoryEntry(r.GetString(0),
                r.IsDBNull(1) ? null : DbValues.ParseEnum<RemediationStatus>(r.GetString(1)), DbValues.ParseEnum<RemediationStatus>(r.GetString(2)),
                r.GetString(3), r.GetNullableString(4), r.GetString(5), DbValues.ParseTime(r.GetString(6))), cancellationToken).ConfigureAwait(false);

            await using var n = c.Command("""
                SELECT n.id, n.kind, n.body, n.progress_percent, u.display_name, n.created_at
                FROM remediation_notes n JOIN users u ON u.id = n.author WHERE n.task_id = $id ORDER BY n.created_at, n.rowid
                """).With("$id", taskId);
            var notes = await n.ReadAllAsync(r => new RemediationNoteView(r.GetString(0), r.GetString(1), r.GetString(2),
                r.IsDBNull(3) ? null : r.GetInt32(3), r.GetString(4), DbValues.ParseTime(r.GetString(5))), cancellationToken).ConfigureAwait(false);

            await using var ve = c.Command("""
                SELECT e.verification_id, e.finding_id, f.display_key, e.evidence_id, fe.summary
                FROM remediation_verification_evidence e JOIN remediation_verifications v ON v.id = e.verification_id
                JOIN findings f ON f.id = e.finding_id JOIN finding_evidence fe ON fe.id = e.evidence_id
                WHERE v.task_id = $id ORDER BY f.display_key
                """).With("$id", taskId);
            var evidence = (await ve.ReadAllAsync(r => (Verification: r.GetString(0), Item: new RemediationEvidenceView(r.GetString(1), r.GetString(2), r.GetString(3), r.GetNullableString(4))),
                cancellationToken).ConfigureAwait(false)).ToLookup(x => x.Verification, x => x.Item);
            await using var v = c.Command("""
                SELECT v.id, v.outcome, v.statement, u.display_name, v.approved_at
                FROM remediation_verifications v JOIN users u ON u.id = v.approved_by WHERE v.task_id = $id ORDER BY v.approved_at, v.rowid
                """).With("$id", taskId);
            var verifications = await v.ReadAllAsync(r => new RemediationVerificationView(r.GetString(0), DbValues.ParseEnum<VerificationOutcome>(r.GetString(1)),
                r.GetString(2), r.GetString(3), DbValues.ParseTime(r.GetString(4)), evidence[r.GetString(0)].ToList()), cancellationToken).ConfigureAwait(false);
            return new RemediationDetail(task, history, notes, verifications);
        }, cancellationToken);

    public Task<RemediationState?> GetStateAsync(string taskId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<RemediationState?>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT t.id, t.project_id, p.status, t.title, t.status, t.progress_percent, t.assignee
                FROM remediation_tasks t JOIN projects p ON p.id = t.project_id WHERE t.id = $id
                """).With("$id", taskId);
            var row = (await cmd.ReadAllAsync(r => (Id: r.GetString(0), Project: r.GetString(1), Active: r.GetString(2) == "active", Title: r.GetString(3),
                Status: DbValues.ParseEnum<RemediationStatus>(r.GetString(4)), Progress: r.GetInt32(5), Assignee: r.GetNullableString(6)), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (row.Id is null)
            {
                return null;
            }
            var findings = await FindingsByTaskAsync(c, [taskId], cancellationToken).ConfigureAwait(false);
            return new RemediationState(row.Id, row.Project, row.Active, row.Title, row.Status, row.Progress, row.Assignee, findings.GetValueOrDefault(taskId) ?? []);
        }, cancellationToken);

    public Task<IReadOnlyList<LinkableFinding>> LinkableFindingsAsync(string projectId, string? taskId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<LinkableFinding>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT f.id, f.display_key, f.title, f.reported_severity, v.status,
                       EXISTS (SELECT 1 FROM remediation_task_findings tf WHERE tf.finding_id = f.id AND tf.task_id = $t)
                FROM findings f JOIN v_finding_current_validation v ON v.finding_id = f.id
                WHERE f.project_id = $p AND v.status IN ('confirmed','risk_accepted','fixed_verified')
                ORDER BY CASE f.reported_severity WHEN 'critical' THEN 0 WHEN 'high' THEN 1 WHEN 'medium' THEN 2 WHEN 'low' THEN 3 ELSE 4 END, f.display_key
                """).With("$p", projectId).With("$t", taskId);
            return await cmd.ReadAllAsync(r => new LinkableFinding(r.GetString(0), r.GetString(1), r.GetString(2), DbValues.ParseEnum<Severity>(r.GetString(3)),
                DbValues.ParseEnum<ValidationStatus>(r.GetString(4)), r.GetInt64(5) == 1), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IReadOnlyDictionary<string, (string ProjectId, ValidationStatus Status)>> FindingStatesAsync(IReadOnlyCollection<string> findingIds, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyDictionary<string, (string, ValidationStatus)>>(async c =>
        {
            var result = new Dictionary<string, (string, ValidationStatus)>(StringComparer.Ordinal);
            foreach (var id in findingIds.Distinct(StringComparer.Ordinal))
            {
                await using var cmd = c.Command("SELECT f.project_id, v.status FROM findings f JOIN v_finding_current_validation v ON v.finding_id = f.id WHERE f.id = $id").With("$id", id);
                foreach (var row in await cmd.ReadAllAsync(r => (r.GetString(0), DbValues.ParseEnum<ValidationStatus>(r.GetString(1))), cancellationToken).ConfigureAwait(false))
                {
                    result[id] = row;
                }
            }
            return result;
        }, cancellationToken);

    public Task<IReadOnlyList<string>> LastConfirmationEvidenceAsync(string findingId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<string>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT ve.evidence_id FROM validation_evidence ve
                JOIN finding_evidence e ON e.id = ve.evidence_id
                WHERE ve.decision_id = (SELECT d.id FROM validation_decisions d WHERE d.finding_id = $f AND d.status = 'confirmed'
                                        ORDER BY d.decided_at DESC, d.rowid DESC LIMIT 1)
                  AND e.integrity_status <> 'failed'
                """).With("$f", findingId);
            return await cmd.ReadAllAsync(r => r.GetString(0), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task CreateAsync(string id, NewRemediationTask task, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                INSERT INTO remediation_tasks (id, project_id, title, description, assignee, priority, due_date, status, progress_percent, created_by, created_at, updated_at)
                VALUES ($id, $p, $t, $d, $a, $pr, $due, 'open', 0, $u, $at, $at)
                """, tx).With("$id", id).With("$p", task.ProjectId).With("$t", task.Title).With("$d", task.Description).With("$a", task.Assignee)
                .With("$pr", DbValues.Enum(task.Priority)).With("$due", task.DueDate is { } d ? DbValues.Date(d) : null).With("$u", db.OperatorUserId).With("$at", DbValues.Time(at)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await InsertLinksAsync(c, tx, id, task.FindingIds, cancellationToken).ConfigureAwait(false);
            await HistoryAsync(c, tx, Guid.CreateVersion7().ToString(), id, null, RemediationStatus.Open, "Remediation item created", null, at, cancellationToken).ConfigureAwait(false);
            var details = new JsonObject
            {
                ["title"] = task.Title,
                ["priority"] = DbValues.Enum(task.Priority),
                ["due_date"] = task.DueDate is { } due ? DbValues.Date(due) : null,
                ["findings"] = new JsonArray(task.FindingIds.Select(f => (JsonNode)f).ToArray()),
            };
            await db.AuditAsync(c, tx, clock, "remediation.created", "remediation_task", id, task.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task UpdateDetailsAsync(RemediationDetailsUpdate update, string projectId, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                UPDATE remediation_tasks SET title = $t, description = $d, assignee = $a, priority = $pr, due_date = $due, updated_at = $at WHERE id = $id
                """, tx).With("$id", update.TaskId).With("$t", update.Title).With("$d", update.Description).With("$a", update.Assignee)
                .With("$pr", DbValues.Enum(update.Priority)).With("$due", update.DueDate is { } d ? DbValues.Date(d) : null).With("$at", DbValues.Time(at)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject
            {
                ["title"] = update.Title,
                ["assignee_set"] = update.Assignee is not null,
                ["priority"] = DbValues.Enum(update.Priority),
                ["due_date"] = update.DueDate is { } due ? DbValues.Date(due) : null,
            };
            await db.AuditAsync(c, tx, clock, "remediation.updated", "remediation_task", update.TaskId, projectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task LinkAsync(string taskId, string projectId, IReadOnlyCollection<string> findingIds, DateTimeOffset at, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            await InsertLinksAsync(c, tx, taskId, findingIds, cancellationToken).ConfigureAwait(false);
            await TouchAsync(c, tx, taskId, at, cancellationToken).ConfigureAwait(false);
            var details = new JsonObject { ["findings"] = new JsonArray(findingIds.Select(f => (JsonNode)f).ToArray()) };
            await db.AuditAsync(c, tx, clock, "remediation.findings_linked", "remediation_task", taskId, projectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task UnlinkAsync(string taskId, string projectId, string findingId, DateTimeOffset at, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("DELETE FROM remediation_task_findings WHERE task_id = $t AND finding_id = $f", tx).With("$t", taskId).With("$f", findingId))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await TouchAsync(c, tx, taskId, at, cancellationToken).ConfigureAwait(false);
            await db.AuditAsync(c, tx, clock, "remediation.finding_unlinked", "remediation_task", taskId, projectId, new JsonObject { ["finding"] = findingId }.ToJsonString(),
                cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task ChangeStatusAsync(string historyId, RemediationState state, RemediationStatusChange change, int progressPercent, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(change);
        return db.WriteAsync(async (c, tx) =>
        {
            var closed = RemediationWorkflow.IsClosed(change.To);
            await using (var cmd = c.Command("""
                UPDATE remediation_tasks SET status = $s, progress_percent = $pg, updated_at = $at,
                       risk_review_due = CASE WHEN $s = 'accepted_risk' THEN $rev ELSE NULL END,
                       assignee = CASE WHEN $s = 'accepted_risk' AND $owner IS NOT NULL THEN $owner ELSE assignee END,
                       resolved_verification_id = NULL,
                       closed_at = CASE WHEN $closed = 1 THEN $at ELSE NULL END
                WHERE id = $id
                """, tx).With("$id", state.TaskId).With("$s", DbValues.Enum(change.To)).With("$pg", progressPercent).With("$at", DbValues.Time(at))
                .With("$rev", change.RiskReviewOn is { } r ? DbValues.Date(r) : null).With("$owner", change.RiskOwner).With("$closed", closed ? 1 : 0))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await HistoryAsync(c, tx, historyId, state.TaskId, state.Status, change.To, change.Reason, null, at, cancellationToken).ConfigureAwait(false);
            var details = new JsonObject
            {
                ["from"] = DbValues.Enum(state.Status),
                ["to"] = DbValues.Enum(change.To),
                ["risk_review_due"] = change.RiskReviewOn is { } rr ? DbValues.Date(rr) : null,
            };
            var action = change.To == RemediationStatus.Reopened ? "remediation.reopened" : "remediation.status_changed";
            await db.AuditAsync(c, tx, clock, action, "remediation_task", state.TaskId, state.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task AddNoteAsync(string noteId, RemediationState state, string kind, string body, int? progressPercent, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("INSERT INTO remediation_notes (id, task_id, kind, body, progress_percent, author, created_at) VALUES ($id, $t, $k, $b, $p, $u, $at)", tx)
                .With("$id", noteId).With("$t", state.TaskId).With("$k", kind).With("$b", body).With("$p", progressPercent).With("$u", db.OperatorUserId).With("$at", DbValues.Time(at)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await using (var upd = c.Command("UPDATE remediation_tasks SET progress_percent = COALESCE($p, progress_percent), updated_at = $at WHERE id = $id", tx)
                .With("$id", state.TaskId).With("$p", progressPercent).With("$at", DbValues.Time(at)))
            {
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject { ["kind"] = kind, ["progress_percent"] = progressPercent };
            await db.AuditAsync(c, tx, clock, "remediation.note_added", "remediation_task", state.TaskId, state.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task AddVerificationAsync(string verificationId, string historyId, RemediationState state, RemediationVerificationCommand command, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);
        return db.WriteAsync(async (c, tx) =>
        {
            var approved = command.Outcome == VerificationOutcome.Approved;
            await using (var cmd = c.Command("INSERT INTO remediation_verifications (id, task_id, outcome, statement, approved_by, approved_at) VALUES ($id, $t, $o, $s, $u, $at)", tx)
                .With("$id", verificationId).With("$t", state.TaskId).With("$o", DbValues.Enum(command.Outcome)).With("$s", command.Statement).With("$u", db.OperatorUserId).With("$at", DbValues.Time(at)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var evidenceCount = 0;
            foreach (var (findingId, evidenceIds) in command.EvidenceByFinding)
            {
                foreach (var evidenceId in evidenceIds)
                {
                    await using var e = c.Command("INSERT INTO remediation_verification_evidence (verification_id, finding_id, evidence_id) VALUES ($v, $f, $e)", tx)
                        .With("$v", verificationId).With("$f", findingId).With("$e", evidenceId);
                    await e.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    evidenceCount++;
                }
            }
            var to = approved ? RemediationStatus.Resolved : RemediationStatus.InProgress;
            await using (var upd = c.Command("""
                UPDATE remediation_tasks SET status = $s, updated_at = $at,
                       progress_percent = CASE WHEN $s = 'resolved' THEN 100 ELSE MIN(progress_percent, 99) END,
                       resolved_verification_id = CASE WHEN $s = 'resolved' THEN $v ELSE NULL END,
                       closed_at = CASE WHEN $s = 'resolved' THEN $at ELSE NULL END
                WHERE id = $id
                """, tx).With("$id", state.TaskId).With("$s", DbValues.Enum(to)).With("$v", verificationId).With("$at", DbValues.Time(at)))
            {
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var reason = approved ? $"Verification approved: {command.Statement}" : $"Verification rejected: {command.Statement}";
            await HistoryAsync(c, tx, historyId, state.TaskId, state.Status, to, reason, verificationId, at, cancellationToken).ConfigureAwait(false);
            var details = new JsonObject
            {
                ["verification_id"] = verificationId,
                ["outcome"] = DbValues.Enum(command.Outcome),
                ["evidence_count"] = evidenceCount,
                ["findings"] = state.Findings.Count,
            };
            await db.AuditAsync(c, tx, clock, approved ? "remediation.verified" : "remediation.verification_rejected", "remediation_task", state.TaskId, state.ProjectId,
                details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static RemediationTaskView MapTask(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetNullableString(4), r.GetNullableString(5),
        DbValues.ParseEnum<RemediationPriority>(r.GetString(6)), r.IsDBNull(7) ? null : DbValues.ParseDate(r.GetString(7)),
        DbValues.ParseEnum<RemediationStatus>(r.GetString(8)), r.GetInt32(9), r.IsDBNull(10) ? null : DbValues.ParseDate(r.GetString(10)),
        r.GetNullableString(11), DbValues.ParseTime(r.GetString(12)), DbValues.ParseTime(r.GetString(13)),
        r.IsDBNull(14) ? null : DbValues.ParseTime(r.GetString(14)), []);

    private static async Task<Dictionary<string, IReadOnlyList<RemediationFindingView>>> FindingsByTaskAsync(SqliteConnection c, IReadOnlyCollection<string> taskIds, CancellationToken ct)
    {
        var result = new Dictionary<string, IReadOnlyList<RemediationFindingView>>(StringComparer.Ordinal);
        if (taskIds.Count == 0)
        {
            return result;
        }
        await using var cmd = c.Command("""
            SELECT tf.task_id, f.id, f.display_key, f.title, f.reported_severity, v.status,
                   (SELECT count(*) FROM finding_evidence e WHERE e.finding_id = f.id)
            FROM remediation_task_findings tf JOIN findings f ON f.id = tf.finding_id JOIN v_finding_current_validation v ON v.finding_id = f.id
            WHERE ($all = 1 OR tf.task_id = $one)
            ORDER BY f.display_key
            """).With("$all", taskIds.Count > 1 ? 1 : 0).With("$one", taskIds.First());
        var rows = await cmd.ReadAllAsync(r => (Task: r.GetString(0), View: new RemediationFindingView(r.GetString(1), r.GetString(2), r.GetString(3),
            DbValues.ParseEnum<Severity>(r.GetString(4)), DbValues.ParseEnum<ValidationStatus>(r.GetString(5)), r.GetInt32(6))), ct).ConfigureAwait(false);
        var wanted = taskIds.ToHashSet(StringComparer.Ordinal);
        foreach (var g in rows.Where(x => wanted.Contains(x.Task)).GroupBy(x => x.Task, StringComparer.Ordinal))
        {
            result[g.Key] = g.Select(x => x.View).ToList();
        }
        return result;
    }

    private static async Task InsertLinksAsync(SqliteConnection c, SqliteTransaction tx, string taskId, IEnumerable<string> findingIds, CancellationToken ct)
    {
        foreach (var findingId in findingIds.Distinct(StringComparer.Ordinal))
        {
            await using var cmd = c.Command("INSERT OR IGNORE INTO remediation_task_findings (task_id, finding_id) VALUES ($t, $f)", tx).With("$t", taskId).With("$f", findingId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task TouchAsync(SqliteConnection c, SqliteTransaction tx, string taskId, DateTimeOffset at, CancellationToken ct)
    {
        await using var cmd = c.Command("UPDATE remediation_tasks SET updated_at = $at WHERE id = $id", tx).With("$id", taskId).With("$at", DbValues.Time(at));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private async Task HistoryAsync(SqliteConnection c, SqliteTransaction tx, string id, string taskId, RemediationStatus? from, RemediationStatus to, string reason,
        string? verificationId, DateTimeOffset at, CancellationToken ct)
    {
        await using var cmd = c.Command("""
            INSERT INTO remediation_status_history (id, task_id, from_status, to_status, reason, verification_id, changed_by, changed_at)
            VALUES ($id, $t, $from, $to, $r, $v, $u, $at)
            """, tx).With("$id", id).With("$t", taskId).With("$from", from is { } f ? DbValues.Enum(f) : null).With("$to", DbValues.Enum(to))
            .With("$r", reason).With("$v", verificationId).With("$u", db.OperatorUserId).With("$at", DbValues.Time(at));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
