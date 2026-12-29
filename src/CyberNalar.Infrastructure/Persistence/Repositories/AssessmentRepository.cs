using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using Microsoft.Data.Sqlite;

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

    // ------------------------------------------------------------------ penghapusan

    /// <summary>
    /// Penghalang penghapusan: data yang dipakai di luar asesmen ini atau sudah menjadi keluaran resmi (remediasi,
    /// versi laporan beku). Temuan yang pertama muncul di asesmen ini ikut terhapus lewat cascade.
    /// </summary>
    private static readonly (string Sql, string Message)[] Blockers =
    [
        ("""
         SELECT count(DISTINCT x.finding_id) FROM (
           SELECT finding_id FROM remediation_task_findings UNION ALL SELECT finding_id FROM remediation_verification_evidence) x
         JOIN findings f ON f.id = x.finding_id WHERE f.first_assessment_id = $a
         """, "{0} of its findings are linked to remediation tasks or verifications."),
        ("""
         SELECT count(DISTINCT i.finding_id) FROM report_version_items i JOIN findings f ON f.id = i.finding_id WHERE f.first_assessment_id = $a
         """, "{0} of its findings appear in a frozen report version."),
        ("""
         SELECT count(DISTINCT f.id) FROM (
           SELECT finding_id, raw_result_id FROM finding_raw_results UNION ALL SELECT finding_id, raw_result_id FROM finding_evidence WHERE raw_result_id IS NOT NULL) l
         JOIN findings f ON f.id = l.finding_id JOIN raw_results r ON r.id = l.raw_result_id JOIN assessment_sources s ON s.id = r.source_id
         WHERE (f.first_assessment_id = $a) <> (s.assessment_id = $a)
         """, "{0} findings are merged with results from another assessment."),
        ("""
         SELECT count(*) FROM validation_decisions v JOIN findings d ON d.id = v.duplicate_of_finding_id JOIN findings f ON f.id = v.finding_id
         WHERE d.first_assessment_id = $a AND f.first_assessment_id <> $a
         """, "{0} findings in other assessments are marked as duplicates of findings here."),
        ("""
         SELECT count(*) FROM ai_analyses x JOIN findings rf ON rf.id = x.related_finding_id JOIN findings f ON f.id = x.finding_id
         WHERE (rf.first_assessment_id = $a) <> (f.first_assessment_id = $a)
         """, "{0} AI correlation reviews connect findings here with another assessment."),
    ];

    public Task<AssessmentDeletionPreview> PreviewDeletionAsync(string assessmentId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(c => PreviewAsync(c, null, assessmentId, cancellationToken), cancellationToken);

    private static async Task<AssessmentDeletionPreview> PreviewAsync(SqliteConnection c, SqliteTransaction? tx, string assessmentId, CancellationToken cancellationToken)
    {
        await using var head = c.Command("""
            SELECT a.name, a.project_id, p.status,
              (SELECT count(*) FROM assessment_sources WHERE assessment_id = a.id),
              (SELECT count(*) FROM findings WHERE first_assessment_id = a.id),
              (SELECT count(*) FROM scan_runs WHERE assessment_id = a.id)
            FROM assessments a JOIN projects p ON p.id = a.project_id WHERE a.id = $a
            """, tx).With("$a", assessmentId);
        var rows = await head.ReadAllAsync(r => (Name: r.GetString(0), Project: r.GetString(1), Status: r.GetString(2), Sources: r.GetInt32(3), Findings: r.GetInt32(4), Scans: r.GetInt32(5)), cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            throw new NotFoundException("Assessment not found.");
        }
        var row = rows[0];
        var blockers = new List<string>();
        // Catatan: proyek terarsip TIDAK lagi menghalangi penghapusan asesmen — pembersihan tetap diizinkan
        // (permintaan pengguna 2026-12-29). Penghalang di bawah hanya menjaga integritas data yang dipakai di tempat lain.
        foreach (var (sql, message) in Blockers)
        {
            await using var cmd = c.Command(sql, tx).With("$a", assessmentId);
            var count = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            if (count > 0)
            {
                blockers.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, message, count));
            }
        }
        return new AssessmentDeletionPreview(assessmentId, row.Project, row.Name, row.Sources, row.Findings, row.Scans, blockers);
    }

    public Task<AssessmentDeletionResult> DeleteAsync(string assessmentId, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            var preview = await PreviewAsync(c, tx, assessmentId, cancellationToken).ConfigureAwait(false);
            if (!preview.CanDelete)
            {
                throw new DomainRuleException("This assessment cannot be deleted: " + string.Join(" ", preview.Blockers));
            }
            var storedPaths = await ReadStringsAsync(c, tx, "SELECT DISTINCT stored_path FROM assessment_sources WHERE assessment_id = $a", assessmentId, cancellationToken).ConfigureAwait(false);
            var scanIds = await ReadStringsAsync(c, tx, "SELECT id FROM scan_runs WHERE assessment_id = $a", assessmentId, cancellationToken).ConfigureAwait(false);
            await ExecAsync(c, tx, "UPDATE purge_guard SET allow_purge = 1 WHERE singleton = 1", null, cancellationToken).ConfigureAwait(false);
            await ExecAsync(c, tx, "DELETE FROM assessments WHERE id = $a", assessmentId, cancellationToken).ConfigureAwait(false);
            await ExecAsync(c, tx, "UPDATE purge_guard SET allow_purge = 0 WHERE singleton = 1", null, cancellationToken).ConfigureAwait(false);
            var stillUsed = await ReadStringsAsync(c, tx, "SELECT DISTINCT stored_path FROM assessment_sources", null, cancellationToken).ConfigureAwait(false);
            var details = System.Text.Json.JsonSerializer.Serialize(new { name = preview.Name, sources = preview.SourceCount, findings = preview.FindingCount, scan_runs = preview.ScanRunCount });
            await db.AuditAsync(c, tx, clock, "assessment.deleted", "assessment", assessmentId, preview.ProjectId, details, cancellationToken).ConfigureAwait(false);
            var unreferenced = storedPaths.Except(stillUsed, StringComparer.Ordinal).ToList();
            return new AssessmentDeletionResult(preview, unreferenced, scanIds.Select(id => $"scans/{id}").ToList());
        }, cancellationToken);

    private static async Task<List<string>> ReadStringsAsync(SqliteConnection c, SqliteTransaction tx, string sql, string? assessmentId, CancellationToken cancellationToken)
    {
        await using var cmd = c.Command(sql, tx);
        if (assessmentId is not null)
        {
            cmd.With("$a", assessmentId);
        }
        return [.. await cmd.ReadAllAsync(r => r.GetString(0), cancellationToken).ConfigureAwait(false)];
    }

    private static async Task ExecAsync(SqliteConnection c, SqliteTransaction tx, string sql, string? assessmentId, CancellationToken cancellationToken)
    {
        await using var cmd = c.Command(sql, tx);
        if (assessmentId is not null)
        {
            cmd.With("$a", assessmentId);
        }
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
