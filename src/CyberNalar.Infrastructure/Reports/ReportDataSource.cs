using System.Text;
using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Reports;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;
using CyberNalar.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Reports;

/// <summary>Membaca semua data laporan dalam satu transaksi baca agar isi laporan konsisten.</summary>
public sealed class ReportDataSource(WorkspaceDatabase db) : IReportDataSource
{
    /// <summary>Isi teks bukti dibaca bila jenisnya teks dan ukurannya wajar; lebih besar dari ini hanya hash.</summary>
    private const long MaxTextEvidenceBytes = 256 * 1024;

    public Task<ReportSourceData> LoadAsync(string projectId, string? assessmentId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            var ct = cancellationToken;
            await using var pc = c.Command("SELECT id, name, asset_owner, purpose FROM projects WHERE id = $p").With("$p", projectId);
            var project = (await pc.ReadAllAsync(r => new ReportProject(r.GetString(0), r.GetString(1), r.GetNullableString(2), r.GetNullableString(3)), ct).ConfigureAwait(false))
                .FirstOrDefault() ?? throw new NotFoundException("Proyek tidak ditemukan.");

            await using var ac = c.Command("SELECT grantor, document_sha256, valid_from, valid_until, revoked_at FROM authorizations WHERE project_id = $p ORDER BY valid_from").With("$p", projectId);
            var auths = await ac.ReadAllAsync(r => new ReportAuthorization(r.GetString(0), r.GetNullableString(1), DbValues.ParseDate(r.GetString(2)), DbValues.ParseDate(r.GetString(3)),
                r.IsDBNull(4) ? null : DbValues.ParseTime(r.GetString(4))), ct).ConfigureAwait(false);

            await using var asc = c.Command("""
                SELECT a.id, a.name, a.asset_type, a.locator, a.criticality,
                       EXISTS (SELECT 1 FROM assessment_sources s WHERE s.asset_id = a.id AND s.withdrawn_at IS NULL AND s.processing_status = 'completed'
                               AND ($a IS NULL OR s.assessment_id = $a))
                FROM assets a WHERE a.project_id = $p ORDER BY a.name
                """).With("$p", projectId).With("$a", assessmentId);
            var assets = await asc.ReadAllAsync(r => new ReportAsset(r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3),
                r.IsDBNull(4) ? null : r.GetInt32(4), r.GetInt64(5) == 1), ct).ConfigureAwait(false);

            await using var sc = c.Command("""
                SELECT s.rule_type, s.pattern_kind, s.pattern, a.name FROM assessment_scopes s LEFT JOIN assets a ON a.id = s.asset_id
                WHERE s.project_id = $p AND ($a IS NULL OR EXISTS (SELECT 1 FROM assessment_scope_links l WHERE l.scope_id = s.id AND l.assessment_id = $a))
                ORDER BY s.rule_type, s.pattern
                """).With("$p", projectId).With("$a", assessmentId);
            var scope = await sc.ReadAllAsync(r => new ReportScopeRule(r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3)), ct).ConfigureAwait(false);

            await using var asm = c.Command("""
                SELECT id, name, domain, purpose, is_verification, created_at, closed_at FROM assessments
                WHERE project_id = $p AND ($a IS NULL OR id = $a) ORDER BY created_at
                """).With("$p", projectId).With("$a", assessmentId);
            var assessments = await asm.ReadAllAsync(r => new ReportAssessment(r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3), r.GetInt64(4) == 1,
                DbValues.ParseTime(r.GetString(5)), r.IsDBNull(6) ? null : DbValues.ParseTime(r.GetString(6))), ct).ConfigureAwait(false);

            await using var tc = c.Command("""
                SELECT s.tool_name, s.tool_version, s.detected_format, s.parser_version, s.engine_version, a.name, s.imported_at, s.raw_count, s.in_scope_count
                FROM assessment_sources s JOIN assessments a ON a.id = s.assessment_id
                WHERE a.project_id = $p AND ($a IS NULL OR a.id = $a) AND s.withdrawn_at IS NULL AND s.processing_status = 'completed'
                ORDER BY s.imported_at
                """).With("$p", projectId).With("$a", assessmentId);
            var tools = await tc.ReadAllAsync(r => new ReportToolRun(r.GetNullableString(0) ?? "Tidak dikenal", r.GetNullableString(1), r.GetNullableString(2) ?? "—",
                r.GetNullableString(3), r.GetNullableString(4), r.GetString(5), DbValues.ParseTime(r.GetString(6)), r.IsDBNull(7) ? 0 : r.GetInt32(7), r.IsDBNull(8) ? 0 : r.GetInt32(8)), ct).ConfigureAwait(false);

            var findings = await FindingsAsync(c, projectId, assessmentId, ct).ConfigureAwait(false);
            var ranking = await RankingAsync(c, projectId, ct).ConfigureAwait(false);

            await using var rc = c.Command("""
                SELECT t.id, t.title, t.status, t.priority, t.assignee, t.due_date, t.progress_percent FROM remediation_tasks t WHERE t.project_id = $p ORDER BY t.created_at
                """).With("$p", projectId);
            var taskRows = await rc.ReadAllAsync(r => (Id: r.GetString(0), Title: r.GetString(1), Status: DbValues.ParseEnum<RemediationStatus>(r.GetString(2)),
                Priority: DbValues.ParseEnum<RemediationPriority>(r.GetString(3)), Assignee: r.GetNullableString(4), Due: r.IsDBNull(5) ? (DateOnly?)null : DbValues.ParseDate(r.GetString(5)),
                Progress: r.GetInt32(6)), ct).ConfigureAwait(false);
            await using var lc = c.Command("SELECT tf.task_id, tf.finding_id FROM remediation_task_findings tf JOIN remediation_tasks t ON t.id = tf.task_id WHERE t.project_id = $p").With("$p", projectId);
            var links = (await lc.ReadAllAsync(r => (r.GetString(0), r.GetString(1)), ct).ConfigureAwait(false)).ToLookup(x => x.Item1, x => x.Item2);
            var remediation = taskRows.Select(t => new ReportRemediation(t.Title, t.Status, t.Priority, t.Assignee, t.Due, t.Progress, links[t.Id].ToList())).ToList();

            var roots = new List<string> { db.Layout.RootPath, Path.GetFullPath(db.Layout.RootPath) };
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                roots.Add(home);
            }
            return new ReportSourceData(project, auths, assets, scope, assessments, tools, findings, ranking, remediation, roots);
        }, cancellationToken);

    private async Task<List<ReportFinding>> FindingsAsync(SqliteConnection c, string projectId, string? assessmentId, CancellationToken ct)
    {
        // Temuan asesmen = temuan yang punya hasil mentah dari sumber asesmen itu.
        await using var fc = c.Command("""
            SELECT f.id, f.display_key, f.title, f.description, f.reported_severity, f.finding_type, f.primary_location, a.name, f.first_assessment_id,
                   f.first_seen_at, v.status
            FROM findings f JOIN v_finding_current_validation v ON v.finding_id = f.id LEFT JOIN assets a ON a.id = f.asset_id
            WHERE f.project_id = $p AND ($a IS NULL OR EXISTS (SELECT 1 FROM v_finding_provenance pv WHERE pv.finding_id = f.id AND pv.assessment_id = $a))
            ORDER BY f.display_key
            """).With("$p", projectId).With("$a", assessmentId);
        var rows = await fc.ReadAllAsync(r => (Id: r.GetString(0), Key: r.GetString(1), Title: r.GetString(2), Description: r.GetNullableString(3),
            Severity: DbValues.ParseEnum<Severity>(r.GetString(4)), Type: r.GetString(5), Location: r.GetNullableString(6), Asset: r.GetNullableString(7),
            Assessment: r.GetNullableString(8), FirstSeen: DbValues.ParseTime(r.GetString(9)), Status: DbValues.ParseEnum<ValidationStatus>(r.GetString(10))), ct).ConfigureAwait(false);

        await using var cw = c.Command("SELECT m.finding_id, m.cwe_id FROM cwe_mappings m JOIN findings f ON f.id = m.finding_id WHERE f.project_id = $p ORDER BY m.is_primary DESC, m.cwe_id").With("$p", projectId);
        var cwes = (await cw.ReadAllAsync(r => (r.GetString(0), r.GetInt32(1)), ct).ConfigureAwait(false)).ToLookup(x => x.Item1, x => x.Item2);

        await using var tl = c.Command("SELECT DISTINCT pv.finding_id, pv.result_tool FROM v_finding_provenance pv JOIN findings f ON f.id = pv.finding_id WHERE f.project_id = $p AND pv.result_tool IS NOT NULL")
            .With("$p", projectId);
        var tools = (await tl.ReadAllAsync(r => (r.GetString(0), r.GetString(1)), ct).ConfigureAwait(false)).ToLookup(x => x.Item1, x => x.Item2);

        await using var dc = c.Command("""
            SELECT d.finding_id, d.id, d.status, d.reason, u.display_name, d.decided_at, d.ai_analysis_seen_id IS NOT NULL
            FROM validation_decisions d JOIN users u ON u.id = d.decided_by JOIN findings f ON f.id = d.finding_id
            WHERE f.project_id = $p ORDER BY d.decided_at, d.rowid
            """).With("$p", projectId);
        var decisions = (await dc.ReadAllAsync(r => (r.GetString(0), new ReportDecision(r.GetString(1), DbValues.ParseEnum<ValidationStatus>(r.GetString(2)), r.GetString(3),
            r.GetString(4), DbValues.ParseTime(r.GetString(5)), r.GetInt64(6) == 1)), ct).ConfigureAwait(false)).ToLookup(x => x.Item1, x => x.Item2);

        await using var ec = c.Command("""
            SELECT e.finding_id, e.id, e.evidence_type, e.origin, e.summary, e.sha256, e.media_type, e.is_sensitive, e.integrity_status, e.stored_path, e.size_bytes,
                   rr.tool_name, rr.rule_id, rr.message, rr.location_uri, rr.start_line
            FROM finding_evidence e JOIN findings f ON f.id = e.finding_id LEFT JOIN raw_results rr ON rr.id = e.raw_result_id
            WHERE f.project_id = $p ORDER BY e.created_at, e.rowid
            """).With("$p", projectId);
        var evidenceRows = await ec.ReadAllAsync(r => (Finding: r.GetString(0), Id: r.GetString(1), Type: r.GetString(2), Origin: r.GetString(3), Summary: r.GetNullableString(4),
            Sha: r.GetNullableString(5), Media: r.GetNullableString(6), Sensitive: r.GetInt64(7) == 1, Integrity: r.GetString(8), Path: r.GetNullableString(9),
            Size: r.GetNullableInt64(10), Tool: r.GetNullableString(11), Rule: r.GetNullableString(12), Message: r.GetNullableString(13), Uri: r.GetNullableString(14),
            Line: r.IsDBNull(15) ? (long?)null : r.GetInt64(15)), ct).ConfigureAwait(false);
        var evidence = new Dictionary<string, List<ReportEvidence>>(StringComparer.Ordinal);
        foreach (var e in evidenceRows)
        {
            string? text = null;
            var isCode = e.Type == "code_snippet";
            if (e.Type == "raw_result")
            {
                var sb = new StringBuilder();
                sb.Append(e.Tool).Append(' ').Append(e.Rule).Append(": ").Append(e.Message);
                if (e.Uri is not null)
                {
                    sb.Append('\n').Append(e.Uri).Append(e.Line is { } l ? $":{l}" : string.Empty);
                }
                text = sb.ToString().Trim();
            }
            else if (e.Path is not null && e.Type is "note" or "code_snippet" or "http_exchange" or "tool_log" && (e.Size ?? 0) <= MaxTextEvidenceBytes)
            {
                text = await ReadTextAsync(e.Path, ct).ConfigureAwait(false);
            }
            (evidence.TryGetValue(e.Finding, out var list) ? list : evidence[e.Finding] = []).Add(new ReportEvidence(e.Id, e.Type, e.Origin, e.Summary, e.Sha, e.Media, e.Sensitive,
                e.Integrity, text, isCode));
        }

        await using var aic = c.Command("""
            SELECT h.finding_id, a.id, a.analysis_kind, a.label, COALESCE(a.narration_text, json_extract(a.output_json, '$.summary')), a.output_json,
                   m.name, m.provider, m.locality, a.data_left_device, a.prompt_version, a.kb_snapshot_id, a.created_at,
                   (SELECT rv.verdict FROM ai_analysis_reviews rv WHERE rv.analysis_id = a.id ORDER BY rv.reviewed_at DESC, rv.rowid DESC LIMIT 1)
            FROM v_finding_latest_hypothesis h JOIN ai_analyses a ON a.id = h.analysis_id JOIN ai_models m ON m.id = a.model_id JOIN findings f ON f.id = h.finding_id
            WHERE f.project_id = $p
            """).With("$p", projectId);
        var ai = (await aic.ReadAllAsync(r => (Finding: r.GetString(0), View: new ReportAiAnalysis(r.GetString(1), r.GetString(2), r.GetNullableString(3), r.GetNullableString(4),
            Remediation(r.GetNullableString(5)), r.GetString(6), r.GetString(7), r.GetString(8) == "remote", r.GetInt64(9) == 1, r.GetNullableString(10), r.GetNullableString(11),
            DbValues.ParseTime(r.GetString(12)), r.GetNullableString(13))), ct).ConfigureAwait(false)).ToDictionary(x => x.Finding, x => x.View, StringComparer.Ordinal);

        await using var refc = c.Command("""
            SELECT h.finding_id, r.title, r.source_id, r.source_version, r.license, r.uri
            FROM v_finding_latest_hypothesis h JOIN ai_analysis_references r ON r.analysis_id = h.analysis_id JOIN findings f ON f.id = h.finding_id
            WHERE f.project_id = $p AND r.cited = 1
            """).With("$p", projectId);
        var refs = (await refc.ReadAllAsync(r => (r.GetString(0), new ReportKbReference(r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5))), ct)
            .ConfigureAwait(false)).ToLookup(x => x.Item1, x => x.Item2);

        return rows.Select(f => new ReportFinding(f.Id, f.Key, f.Title, f.Description, f.Severity, f.Type, cwes[f.Id].Distinct().ToList(), f.Location, f.Asset,
            tools[f.Id].Order(StringComparer.Ordinal).ToList(), f.Assessment, f.FirstSeen, f.Status, decisions[f.Id].ToList(),
            evidence.GetValueOrDefault(f.Id) ?? [], ai.GetValueOrDefault(f.Id), refs[f.Id].ToList())).ToList();
    }

    private static async Task<ReportRanking?> RankingAsync(SqliteConnection c, string projectId, CancellationToken ct)
    {
        await using var rk = c.Command("""
            SELECT id, method, method_version, weighting, use_ai_hypothesis, created_at, json_extract(sensitivity_json, '$.one_at_a_time.min_kendall_tau')
            FROM priority_rankings WHERE project_id = $p ORDER BY created_at DESC, rowid DESC LIMIT 1
            """).With("$p", projectId);
        var row = (await rk.ReadAllAsync(r => (Id: r.GetString(0), Method: r.GetString(1), Version: r.GetString(2), Weighting: r.GetString(3), Ai: r.GetInt64(4) == 1,
            At: DbValues.ParseTime(r.GetString(5)), Tau: r.IsDBNull(6) ? (double?)null : r.GetDouble(6)), ct).ConfigureAwait(false)).FirstOrDefault();
        if (row.Id is null)
        {
            return null;
        }
        await using var items = c.Command("SELECT finding_id, rank, score, technical_severity FROM priority_ranking_items WHERE ranking_id = $r").With("$r", row.Id);
        var byFinding = (await items.ReadAllAsync(r => (r.GetString(0), new ReportPriority(r.GetInt32(1), r.GetDouble(2), r.IsDBNull(3) ? null : r.GetDouble(3))), ct)
            .ConfigureAwait(false)).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.Ordinal);
        return new ReportRanking(row.Method, row.Version, row.Weighting, row.Ai, row.At, row.Tau, byFinding);
    }

    private static IReadOnlyList<string> Remediation(string? outputJson)
    {
        if (string.IsNullOrEmpty(outputJson))
        {
            return [];
        }
        try
        {
            return (JsonNode.Parse(outputJson)?["remediation"] as JsonArray ?? [])
                .Select(n => n?["step"]?.GetValue<string>()).OfType<string>().Where(s => s.Length > 0).Take(5).ToList();
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private async Task<string?> ReadTextAsync(string relativePath, CancellationToken ct)
    {
        try
        {
            var path = db.Layout.Resolve(relativePath);
            var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            // Berkas biner (byte NUL) tidak ditampilkan sebagai teks.
            return Array.IndexOf(bytes, (byte)0) >= 0 ? null : Encoding.UTF8.GetString(bytes);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
