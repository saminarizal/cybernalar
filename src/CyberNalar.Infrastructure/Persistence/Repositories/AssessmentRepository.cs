using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Assessments;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

public sealed class AssessmentRepository(WorkspaceDatabase db, IClock clock) : IAssessmentRepository
{
    public Task<IReadOnlyList<AssessmentSummary>> ListAsync(string? projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<AssessmentSummary>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT a.id, a.project_id, a.name, a.domain, a.purpose, a.is_verification, a.status, a.created_at, p.name,
                  (SELECT count(*) FROM assessment_sources s WHERE s.assessment_id = a.id AND s.withdrawn_at IS NULL),
                  (SELECT count(*) FROM findings f WHERE f.first_assessment_id = a.id),
                  (SELECT max(imported_at) FROM assessment_sources s WHERE s.assessment_id = a.id)
                FROM assessments a JOIN projects p ON p.id = a.project_id
                WHERE ($p IS NULL OR a.project_id = $p)
                ORDER BY a.created_at DESC
                """).With("$p", projectId);
            return await cmd.ReadAllAsync(r => new AssessmentSummary(
                Assessment.Restore(r.GetString(0), r.GetString(1), r.GetString(2), DbValues.ParseEnum<AssessmentDomain>(r.GetString(3)), r.GetNullableString(4), r.GetInt64(5) == 1, DbValues.ParseEnum<AssessmentStatus>(r.GetString(6)), DbValues.ParseTime(r.GetString(7))),
                r.GetString(8), r.GetInt32(9), r.GetInt32(10), r.IsDBNull(11) ? null : DbValues.ParseTime(r.GetString(11))), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<Assessment?> GetAsync(string assessmentId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command("SELECT id, project_id, name, domain, purpose, is_verification, status, created_at FROM assessments WHERE id = $id").With("$id", assessmentId);
            return (await cmd.ReadAllAsync(r => Assessment.Restore(r.GetString(0), r.GetString(1), r.GetString(2), DbValues.ParseEnum<AssessmentDomain>(r.GetString(3)), r.GetNullableString(4),
                r.GetInt64(5) == 1, DbValues.ParseEnum<AssessmentStatus>(r.GetString(6)), DbValues.ParseTime(r.GetString(7))), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        }, cancellationToken);

    public Task AddAsync(Assessment assessment, IReadOnlyCollection<string> scopeRuleIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        ArgumentNullException.ThrowIfNull(scopeRuleIds);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("INSERT INTO assessments (id, project_id, name, domain, purpose, is_verification, status, created_by, created_at) VALUES ($id, $p, $n, $d, $pu, $v, 'draft', $u, $at)", tx)
                .With("$id", assessment.Id).With("$p", assessment.ProjectId).With("$n", assessment.Name).With("$d", DbValues.Enum(assessment.Domain))
                .With("$pu", assessment.Purpose).With("$v", assessment.IsVerification ? 1 : 0).With("$u", db.OperatorUserId).With("$at", DbValues.Time(assessment.CreatedAt)))
            {
                await ProjectRepository.ExecuteUniqueAsync(cmd, "The assessment name is already used in this project.", cancellationToken).ConfigureAwait(false);
            }
            foreach (var scopeId in scopeRuleIds.Distinct(StringComparer.Ordinal))
            {
                // Hanya aturan milik proyek yang sama yang dapat ditautkan.
                await using var link = c.Command("INSERT INTO assessment_scope_links (assessment_id, scope_id) SELECT $a, id FROM assessment_scopes WHERE id = $s AND project_id = $p", tx)
                    .With("$a", assessment.Id).With("$s", scopeId).With("$p", assessment.ProjectId);
                await link.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await db.AuditAsync(c, tx, clock, "assessment.created", "assessment", assessment.Id, assessment.ProjectId, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }
}
