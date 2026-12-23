using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>Angka ikhtisar langsung dari basis data; tidak ada angka contoh atau angka tertanam.</summary>
public sealed class DashboardQueries(WorkspaceDatabase db) : IDashboardQueries
{
    private const string Resolved = "('false_positive','duplicate','not_applicable','fixed_verified','risk_accepted')";

    public Task<DashboardSnapshot> GetAsync(string? projectId, DateOnly today, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            var ct = cancellationToken;
            await using var counts = c.Command("""
                SELECT (SELECT count(*) FROM projects WHERE status = 'active' AND ($p IS NULL OR id = $p)),
                       (SELECT count(*) FROM assessments WHERE $p IS NULL OR project_id = $p),
                       (SELECT count(*) FROM findings WHERE $p IS NULL OR project_id = $p)
                """).With("$p", projectId);
            var totals = (await counts.ReadAllAsync(r => (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)), ct).ConfigureAwait(false)).Single();

            await using var sev = c.Command("SELECT reported_severity, count(*) FROM findings WHERE $p IS NULL OR project_id = $p GROUP BY reported_severity").With("$p", projectId);
            var bySeverity = (await sev.ReadAllAsync(r => (DbValues.ParseEnum<Severity>(r.GetString(0)), r.GetInt32(1)), ct).ConfigureAwait(false)).ToDictionary(x => x.Item1, x => x.Item2);

            await using var val = c.Command("SELECT v.status, count(*) FROM v_finding_current_validation v JOIN findings f ON f.id = v.finding_id WHERE $p IS NULL OR f.project_id = $p GROUP BY v.status").With("$p", projectId);
            var byValidation = (await val.ReadAllAsync(r => (DbValues.ParseEnum<ValidationStatus>(r.GetString(0)), r.GetInt32(1)), ct).ConfigureAwait(false)).ToDictionary(x => x.Item1, x => x.Item2);

            await using var open = c.Command($"""
                SELECT f.reported_severity, count(*) FROM findings f JOIN v_finding_current_validation v ON v.finding_id = f.id
                WHERE ($p IS NULL OR f.project_id = $p) AND v.status NOT IN {Resolved} GROUP BY f.reported_severity
                """).With("$p", projectId);
            var unresolvedBySeverity = (await open.ReadAllAsync(r => (DbValues.ParseEnum<Severity>(r.GetString(0)), r.GetInt32(1)), ct).ConfigureAwait(false)).ToDictionary(x => x.Item1, x => x.Item2);

            await using var exp = c.Command("""
                SELECT p.id, p.name, max(a.valid_until) FROM authorizations a JOIN projects p ON p.id = a.project_id
                WHERE p.status = 'active' AND a.revoked_at IS NULL AND a.valid_until >= $today AND ($p IS NULL OR p.id = $p)
                GROUP BY p.id HAVING max(a.valid_until) <= $limit ORDER BY 3
                """).With("$p", projectId).With("$today", DbValues.Date(today)).With("$limit", DbValues.Date(today.AddDays(14)));
            var expiring = await exp.ReadAllAsync(r =>
            {
                var until = DbValues.ParseDate(r.GetString(2));
                return new ExpiringAuthorization(r.GetString(0), r.GetString(1), until, until.DayNumber - today.DayNumber);
            }, ct).ConfigureAwait(false);

            await using var rem = c.Command("""
                SELECT status, count(*), sum(CASE WHEN due_date < $today AND status NOT IN ('resolved','accepted_risk') THEN 1 ELSE 0 END)
                FROM remediation_tasks WHERE $p IS NULL OR project_id = $p GROUP BY status
                """).With("$p", projectId).With("$today", DbValues.Date(today));
            var remRows = await rem.ReadAllAsync(r => (DbValues.ParseEnum<RemediationStatus>(r.GetString(0)), r.GetInt32(1), r.IsDBNull(2) ? 0 : r.GetInt32(2)), ct).ConfigureAwait(false);

            await using var cov = c.Command("""
                SELECT (SELECT count(*) FROM assets WHERE $p IS NULL OR project_id = $p),
                       (SELECT count(*) FROM assets a WHERE ($p IS NULL OR a.project_id = $p) AND EXISTS (
                            SELECT 1 FROM assessment_sources s WHERE s.asset_id = a.id AND s.processing_status = 'completed' AND s.withdrawn_at IS NULL)),
                       (SELECT count(*) FROM assessments a WHERE ($p IS NULL OR a.project_id = $p) AND EXISTS (
                            SELECT 1 FROM assessment_sources s WHERE s.assessment_id = a.id AND s.processing_status = 'completed' AND s.withdrawn_at IS NULL)),
                       (SELECT count(*) FROM v_finding_current_validation v JOIN findings f ON f.id = v.finding_id
                            WHERE ($p IS NULL OR f.project_id = $p) AND v.status NOT IN ('not_validated','under_review','needs_more_evidence'))
                """).With("$p", projectId);
            var c4 = (await cov.ReadAllAsync(r => (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)), ct).ConfigureAwait(false)).Single();

            await using var ai = c.Command("""
                SELECT (SELECT count(*) FROM v_finding_latest_hypothesis h JOIN findings f ON f.id = h.finding_id WHERE h.analysis_id IS NOT NULL AND ($p IS NULL OR f.project_id = $p)),
                       (SELECT count(*) FROM ai_analyses a JOIN findings f ON f.id = a.finding_id WHERE ($p IS NULL OR f.project_id = $p)),
                       (SELECT count(DISTINCT r.analysis_id) FROM ai_analysis_reviews r JOIN ai_analyses a ON a.id = r.analysis_id JOIN findings f ON f.id = a.finding_id
                            WHERE ($p IS NULL OR f.project_id = $p)),
                       (SELECT count(*) FROM ai_analyses a JOIN findings f ON f.id = a.finding_id WHERE a.data_left_device = 1 AND ($p IS NULL OR f.project_id = $p))
                """).With("$p", projectId);
            var a4 = (await ai.ReadAllAsync(r => (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)), ct).ConfigureAwait(false)).Single();
            await using var labels = c.Command("""
                SELECT COALESCE(h.label, 'unlabeled'), count(*) FROM v_finding_latest_hypothesis h JOIN findings f ON f.id = h.finding_id
                WHERE h.analysis_id IS NOT NULL AND ($p IS NULL OR f.project_id = $p) GROUP BY 1
                """).With("$p", projectId);
            var labelCounts = (await labels.ReadAllAsync(r => (r.GetString(0), r.GetInt32(1)), ct).ConfigureAwait(false)).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.Ordinal);

            // Peringkat terbaru (per proyek yang dipilih, atau yang paling baru di workspace); hanya temuan terkonfirmasi.
            await using var top = c.Command("""
                SELECT f.id, f.display_key, f.title, f.reported_severity, i.rank, i.score, p.name
                FROM priority_ranking_items i JOIN findings f ON f.id = i.finding_id JOIN projects p ON p.id = f.project_id
                JOIN v_finding_current_validation v ON v.finding_id = f.id
                WHERE i.ranking_id = (SELECT id FROM priority_rankings WHERE $p IS NULL OR project_id = $p ORDER BY created_at DESC, rowid DESC LIMIT 1)
                  AND v.status = 'confirmed'
                ORDER BY i.rank LIMIT 5
                """).With("$p", projectId);
            var priorities = await top.ReadAllAsync(r => new DashboardPriority(r.GetString(0), r.GetString(1), r.GetString(2), DbValues.ParseEnum<Severity>(r.GetString(3)),
                r.GetInt32(4), r.GetDouble(5), r.GetString(6)), ct).ConfigureAwait(false);

            await using var act = c.Command("""
                SELECT l.occurred_at, l.action, l.object_type, p.name FROM audit_logs l LEFT JOIN projects p ON p.id = l.project_id
                WHERE $p IS NULL OR l.project_id = $p ORDER BY l.seq DESC LIMIT 8
                """).With("$p", projectId);
            var activity = await act.ReadAllAsync(r => new DashboardActivity(DbValues.ParseTime(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetNullableString(3)), ct).ConfigureAwait(false);
            await using var week = c.Command("SELECT count(*) FROM audit_logs WHERE occurred_at >= $since AND ($p IS NULL OR project_id = $p)")
                .With("$p", projectId).With("$since", DbValues.Date(today.AddDays(-7)));
            var lastWeek = (int)await week.ScalarLongAsync(ct).ConfigureAwait(false);

            var unresolved = unresolvedBySeverity.Values.Sum();
            return new DashboardSnapshot(totals.Item1, totals.Item2, totals.Item3, bySeverity, byValidation, expiring)
            {
                Unresolved = unresolved,
                UnresolvedBySeverity = unresolvedBySeverity,
                RemediationByStatus = remRows.ToDictionary(x => x.Item1, x => x.Item2),
                RemediationOverdue = remRows.Sum(x => x.Item3),
                Coverage = new DashboardCoverage(c4.Item1, c4.Item2, totals.Item2, c4.Item3, totals.Item3, c4.Item4),
                Ai = new DashboardAiStatus(a4.Item1, a4.Item2, a4.Item3, a4.Item4, labelCounts),
                TopPriorities = priorities,
                Activity = activity,
                ActivityLast7Days = lastWeek,
            };
        }, cancellationToken);
}
