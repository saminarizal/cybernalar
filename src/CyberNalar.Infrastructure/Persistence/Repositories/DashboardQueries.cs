using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>Angka ikhtisar langsung dari basis data; tidak ada angka contoh.</summary>
public sealed class DashboardQueries(WorkspaceDatabase db) : IDashboardQueries
{
    public Task<DashboardSnapshot> GetAsync(string? projectId, DateOnly today, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var counts = c.Command("""
                SELECT (SELECT count(*) FROM projects WHERE status = 'active' AND ($p IS NULL OR id = $p)),
                       (SELECT count(*) FROM assessments WHERE $p IS NULL OR project_id = $p),
                       (SELECT count(*) FROM findings WHERE $p IS NULL OR project_id = $p)
                """).With("$p", projectId);
            var totals = (await counts.ReadAllAsync(r => (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)), cancellationToken).ConfigureAwait(false)).Single();

            await using var sev = c.Command("SELECT reported_severity, count(*) FROM findings WHERE $p IS NULL OR project_id = $p GROUP BY reported_severity").With("$p", projectId);
            var bySeverity = (await sev.ReadAllAsync(r => (DbValues.ParseEnum<Severity>(r.GetString(0)), r.GetInt32(1)), cancellationToken).ConfigureAwait(false)).ToDictionary(x => x.Item1, x => x.Item2);

            await using var val = c.Command("SELECT v.status, count(*) FROM v_finding_current_validation v JOIN findings f ON f.id = v.finding_id WHERE $p IS NULL OR f.project_id = $p GROUP BY v.status").With("$p", projectId);
            var byValidation = (await val.ReadAllAsync(r => (DbValues.ParseEnum<ValidationStatus>(r.GetString(0)), r.GetInt32(1)), cancellationToken).ConfigureAwait(false)).ToDictionary(x => x.Item1, x => x.Item2);

            await using var exp = c.Command("""
                SELECT p.id, p.name, max(a.valid_until) FROM authorizations a JOIN projects p ON p.id = a.project_id
                WHERE p.status = 'active' AND a.revoked_at IS NULL AND a.valid_until >= $today AND ($p IS NULL OR p.id = $p)
                GROUP BY p.id HAVING max(a.valid_until) <= $limit ORDER BY 3
                """).With("$p", projectId).With("$today", DbValues.Date(today)).With("$limit", DbValues.Date(today.AddDays(14)));
            var expiring = await exp.ReadAllAsync(r =>
            {
                var until = DbValues.ParseDate(r.GetString(2));
                return new ExpiringAuthorization(r.GetString(0), r.GetString(1), until, until.DayNumber - today.DayNumber);
            }, cancellationToken).ConfigureAwait(false);

            return new DashboardSnapshot(totals.Item1, totals.Item2, totals.Item3, bySeverity, byValidation, expiring);
        }, cancellationToken);
}
