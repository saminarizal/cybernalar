using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Domain;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Scopes;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>
/// Penyimpanan proses impor (ADR-0012 penulis tunggal, ADR-0019). Hasil mentah tidak pernah diubah;
/// temuan dibuat atau digabung berdasarkan fingerprint per proyek; setiap tahap penting diaudit.
/// </summary>
public sealed class ImportRepository(WorkspaceDatabase db, IClock clock) : IImportRepository
{
    public Task<ImportSourceSummary?> FindActiveDuplicateAsync(string assessmentId, string sha256, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"{SelectSummary} WHERE s.assessment_id = $a AND s.sha256 = $sha AND s.processing_status NOT IN ('failed','cancelled') AND s.withdrawn_at IS NULL LIMIT 1")
                .With("$a", assessmentId).With("$sha", sha256);
            return (await cmd.ReadAllAsync(MapSummary, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        }, cancellationToken);

    public Task CreateSourceAsync(NewImportSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return db.WriteAsync(async (c, tx) =>
        {
            var now = DbValues.Time(source.StartedAt);
            await using (var job = c.Command("INSERT INTO engine_jobs (id, kind, status, request_sha256, contract_version, related_type, related_id, created_at) VALUES ($id, 'import.parse', 'running', $sha, $v, 'assessment_source', $src, $at)", tx)
                .With("$id", source.JobId).With("$sha", source.RequestSha256).With("$v", EngineContract.Version).With("$src", source.SourceId).With("$at", now))
            {
                await job.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await using (var insert = c.Command("""
                INSERT INTO assessment_sources (id, assessment_id, asset_id, original_filename, stored_path, sha256, size_bytes, engine_version, engine_job_id, processing_status, imported_by, imported_at)
                VALUES ($id, $a, $asset, $name, $path, $sha, $size, $ev, $job, 'queued', $u, $at)
                """, tx)
                .With("$id", source.SourceId).With("$a", source.AssessmentId).With("$asset", source.AssetId).With("$name", source.File.OriginalName)
                .With("$path", source.File.RelativePath).With("$sha", source.File.Sha256).With("$size", source.File.SizeBytes).With("$ev", source.EngineVersion)
                .With("$job", source.JobId).With("$u", db.OperatorUserId).With("$at", now))
            {
                try
                {
                    await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 19 && ex.Message.Contains("UNIQUE", StringComparison.Ordinal))
                {
                    throw new DomainRuleException("The same file is being or has already been imported into this assessment.");
                }
            }
            await using (var status = c.Command("UPDATE assessments SET status = 'importing' WHERE id = $a AND status IN ('draft','ready')", tx).With("$a", source.AssessmentId))
            {
                await status.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject
            {
                ["file"] = source.File.OriginalName,
                ["sha256"] = source.File.Sha256,
                ["size_bytes"] = source.File.SizeBytes,
                ["asset_id"] = source.AssetId,
                ["engine_job_id"] = source.JobId,
            };
            await db.AuditAsync(c, tx, clock, "import.started", "assessment_source", source.SourceId, source.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task SetStageAsync(string sourceId, string stage, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            await using var cmd = c.Command("UPDATE assessment_sources SET processing_status = $s WHERE id = $id AND processing_status NOT IN ('completed','failed','cancelled')", tx)
                .With("$s", stage).With("$id", sourceId);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task FailAsync(string sourceId, string jobId, string projectId, bool cancelled, string code, string reason, DateTimeOffset finishedAt, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            var status = cancelled ? "cancelled" : "failed";
            var at = DbValues.Time(finishedAt);
            var text = $"{code}: {reason}";
            if (text.Length > 2000)
            {
                text = text[..2000];
            }
            await using (var cmd = c.Command("""
                UPDATE assessment_sources SET processing_status = $s, failure_reason = $r, finished_at = $at,
                  support_level = CASE WHEN $code = 'unsupported_format' THEN 'L0' ELSE support_level END
                WHERE id = $id AND processing_status NOT IN ('completed','failed','cancelled')
                """, tx).With("$s", status).With("$r", text).With("$at", at).With("$code", code).With("$id", sourceId))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await using (var job = c.Command("UPDATE engine_jobs SET status = $s, error_code = $code, finished_at = $at WHERE id = $id", tx)
                .With("$s", status).With("$code", code).With("$at", at).With("$id", jobId))
            {
                await job.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await RefreshAssessmentStatusAsync(c, tx, sourceId, cancellationToken).ConfigureAwait(false);
            var details = new JsonObject { ["code"] = code, ["reason"] = reason, ["engine_job_id"] = jobId };
            await db.AuditAsync(c, tx, clock, cancelled ? "import.cancelled" : "import.failed", "assessment_source", sourceId, projectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<ImportOutcome> CompleteAsync(ImportCompletion completion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(completion);
        return db.WriteAsync(async (c, tx) =>
        {
            var now = DbValues.Time(completion.FinishedAt);
            var rawIds = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var planned in completion.Plan.RawResults)
            {
                rawIds[planned.Raw.JsonPointer] = await InsertRawAsync(c, tx, completion.SourceId, planned, now, cancellationToken).ConfigureAwait(false);
            }
            var rawById = completion.Plan.RawResults.ToDictionary(r => r.Raw.JsonPointer, r => r.Raw, StringComparer.Ordinal);
            int created = 0, merged = 0;
            foreach (var finding in completion.Plan.Findings)
            {
                var (findingId, isNew) = await UpsertFindingAsync(c, tx, completion, finding, now, cancellationToken).ConfigureAwait(false);
                if (isNew)
                {
                    created++;
                }
                else
                {
                    merged++;
                }
                for (var i = 0; i < finding.MemberPointers.Count; i++)
                {
                    var pointer = finding.MemberPointers[i];
                    var rule = isNew ? (i == 0 ? "primary" : finding.CorrelationRule) : CrossImportRule(finding.Type);
                    await LinkAsync(c, tx, findingId, rawIds[pointer], rawById[pointer], rule, now, cancellationToken).ConfigureAwait(false);
                }
                await MapCweAsync(c, tx, findingId, finding.CweIds, now, cancellationToken).ConfigureAwait(false);
                await MapVulnsAsync(c, tx, findingId, finding.VulnIds, now, cancellationToken).ConfigureAwait(false);
            }

            var info = completion.Source;
            var warnings = new JsonArray(completion.Warnings.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
            await using (var update = c.Command("""
                UPDATE assessment_sources SET detected_format = $fmt, support_level = $lvl, tool_name = $tool, tool_version = $tv, parser_version = $pv,
                  processing_status = 'completed', raw_count = $raw, in_scope_count = $in, quarantined_count = $q, new_finding_count = $new,
                  merged_finding_count = $merged, warnings_json = $w, finished_at = $at
                WHERE id = $id
                """, tx)
                .With("$fmt", info.DetectedFormat).With("$lvl", info.SupportLevel).With("$tool", info.ToolName).With("$tv", info.ToolVersion).With("$pv", info.ParserVersion)
                .With("$raw", completion.Plan.RawResults.Count).With("$in", completion.Plan.InScopeCount).With("$q", completion.Plan.QuarantinedCount)
                .With("$new", created).With("$merged", merged).With("$w", warnings.ToJsonString()).With("$at", now).With("$id", completion.SourceId))
            {
                await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await using (var job = c.Command("UPDATE engine_jobs SET status = 'succeeded', finished_at = $at WHERE id = $id", tx).With("$at", now).With("$id", completion.JobId))
            {
                await job.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await RefreshAssessmentStatusAsync(c, tx, completion.SourceId, cancellationToken).ConfigureAwait(false);
            var details = new JsonObject
            {
                ["format"] = info.DetectedFormat,
                ["support_level"] = info.SupportLevel,
                ["tool"] = info.ToolName,
                ["tool_version"] = info.ToolVersion,
                ["parser_version"] = info.ParserVersion,
                ["raw"] = completion.Plan.RawResults.Count,
                ["in_scope"] = completion.Plan.InScopeCount,
                ["quarantined"] = completion.Plan.QuarantinedCount,
                ["new_findings"] = created,
                ["merged_findings"] = merged,
            };
            await db.AuditAsync(c, tx, clock, "import.completed", "assessment_source", completion.SourceId, completion.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
            return new ImportOutcome(completion.SourceId, info.DetectedFormat, info.SupportLevel, info.ToolName, info.ToolVersion,
                completion.Plan.RawResults.Count, completion.Plan.InScopeCount, completion.Plan.QuarantinedCount, created, merged, completion.Warnings);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<ImportSourceSummary>> ListSourcesAsync(string? projectId, string? assessmentId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ImportSourceSummary>>(async c =>
        {
            await using var cmd = c.Command($"{SelectSummary} WHERE ($p IS NULL OR a.project_id = $p) AND ($a IS NULL OR s.assessment_id = $a) ORDER BY s.imported_at DESC")
                .With("$p", projectId).With("$a", assessmentId);
            return await cmd.ReadAllAsync(MapSummary, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    // ------------------------------------------------------------------ internal

    private const string SelectSummary = """
        SELECT s.id, s.assessment_id, a.name, a.project_id, ast.name, s.original_filename, s.sha256, s.size_bytes, s.detected_format, s.support_level,
          s.tool_name, s.tool_version, s.parser_version, s.engine_version, s.processing_status, s.failure_reason, s.raw_count, s.in_scope_count,
          s.quarantined_count, s.new_finding_count, s.merged_finding_count, s.warnings_json, s.imported_at, s.finished_at, s.withdrawn_at
        FROM assessment_sources s
        JOIN assessments a ON a.id = s.assessment_id
        LEFT JOIN assets ast ON ast.id = s.asset_id
        """;

    private static ImportSourceSummary MapSummary(SqliteDataReader r)
    {
        static int? Int(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
        var warnings = r.IsDBNull(21) ? [] : JsonSerializer.Deserialize<List<string>>(r.GetString(21)) ?? [];
        return new ImportSourceSummary(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetNullableString(4), r.GetString(5), r.GetString(6), r.GetInt64(7),
            r.GetString(8), r.GetNullableString(9), r.GetNullableString(10), r.GetNullableString(11), r.GetNullableString(12), r.GetString(13), r.GetString(14), r.GetNullableString(15),
            Int(r, 16), Int(r, 17), Int(r, 18), Int(r, 19), Int(r, 20), warnings, DbValues.ParseTime(r.GetString(22)),
            r.IsDBNull(23) ? null : DbValues.ParseTime(r.GetString(23)), !r.IsDBNull(24));
    }

    private static async Task RefreshAssessmentStatusAsync(SqliteConnection c, SqliteTransaction tx, string sourceId, CancellationToken cancellationToken)
    {
        await using var cmd = c.Command("""
            UPDATE assessments SET status = CASE
                WHEN EXISTS (SELECT 1 FROM assessment_sources s WHERE s.assessment_id = assessments.id AND s.processing_status NOT IN ('completed','failed','cancelled')) THEN 'importing'
                WHEN EXISTS (SELECT 1 FROM assessment_sources s WHERE s.assessment_id = assessments.id AND s.processing_status = 'completed' AND s.withdrawn_at IS NULL) THEN 'ready'
                ELSE 'draft' END
            WHERE id = (SELECT assessment_id FROM assessment_sources WHERE id = $src) AND status <> 'archived'
            """, tx).With("$src", sourceId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> InsertRawAsync(SqliteConnection c, SqliteTransaction tx, string sourceId, PlannedRawResult planned, string now, CancellationToken cancellationToken)
    {
        var raw = planned.Raw;
        var id = Guid.CreateVersion7().ToString();
        var loc = raw.Location;
        int? start = loc?.StartLine, end = loc?.EndLine;
        if (start is not null && end is not null && end < start)
        {
            end = null;
        }
        var locationUri = raw.Web?.Url ?? loc?.Uri;
        await using var cmd = c.Command("""
            INSERT INTO raw_results (id, source_id, json_pointer, rule_id, reported_level, reported_severity, message, location_uri, start_line, start_column,
              end_line, end_column, raw_json, raw_sha256, scope_decision, created_at, tool_name, finding_type, reported_confidence, tool_status, secret_masked, details_json)
            VALUES ($id, $src, $ptr, $rule, $lvl, $sev, $msg, $uri, $sl, $sc, $el, $ec, $raw, $rsha, $scope, $at, $tool, $type, $conf, $ts, $masked, $details)
            """, tx)
            .With("$id", id).With("$src", sourceId).With("$ptr", raw.JsonPointer).With("$rule", raw.RuleId).With("$lvl", raw.ReportedLevel)
            .With("$sev", DbValues.Enum(ImportPlanner.ParseSeverity(raw.ReportedSeverity))).With("$msg", raw.Message).With("$uri", locationUri)
            .With("$sl", start).With("$sc", loc?.StartColumn).With("$el", end).With("$ec", loc?.EndColumn)
            .With("$raw", raw.RawJson.GetRawText()).With("$rsha", raw.RawSha256).With("$scope", ScopeValue(planned.Scope)).With("$at", now)
            .With("$tool", raw.ToolName).With("$type", raw.FindingType).With("$conf", raw.ReportedConfidence).With("$ts", raw.ToolStatus)
            .With("$masked", raw.SecretMasked ? 1 : 0).With("$details", Details(raw));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return id;
    }

    private static string ScopeValue(ScopeOutcome outcome) => outcome switch
    {
        ScopeOutcome.InScope => "in_scope",
        ScopeOutcome.Excluded => "excluded",
        _ => "out_of_scope_quarantined",
    };

    private static string Details(RawResultDto raw)
    {
        var details = new JsonObject
        {
            ["title"] = raw.Title,
            ["snippet"] = raw.Snippet,
            ["help_uri"] = raw.HelpUri,
            ["tool_fingerprint"] = raw.ToolFingerprint,
            ["cwe_ids"] = new JsonArray(raw.CweIds.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
            ["vuln_ids"] = new JsonArray(raw.VulnIds.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
        };
        if (raw.Package is { } p)
        {
            details["package"] = new JsonObject { ["ecosystem"] = p.Ecosystem, ["name"] = p.Name, ["version"] = p.Version, ["fixed_version"] = p.FixedVersion, ["manifest"] = p.Manifest };
        }
        if (raw.Web is { } w)
        {
            details["web"] = new JsonObject { ["method"] = w.Method, ["url"] = w.Url, ["param"] = w.Param };
        }
        return details.ToJsonString();
    }

    private async Task<(string Id, bool IsNew)> UpsertFindingAsync(SqliteConnection c, SqliteTransaction tx, ImportCompletion completion, PlannedFinding finding, string now, CancellationToken cancellationToken)
    {
        await using (var find = c.Command("SELECT id, reported_severity, reported_confidence FROM findings WHERE project_id = $p AND fingerprint = $fp", tx)
            .With("$p", completion.ProjectId).With("$fp", finding.Fingerprint))
        {
            var existing = (await find.ReadAllAsync(r => (r.GetString(0), r.GetString(1), r.GetNullableString(2)), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (existing.Item1 is not null)
            {
                var severity = Stronger(DbValues.ParseEnum<Severity>(existing.Item2), finding.Severity);
                var confidence = StrongerConfidence(existing.Item3, finding.Confidence);
                await using var update = c.Command("UPDATE findings SET last_seen_at = $at, reported_severity = $sev, reported_confidence = $conf WHERE id = $id", tx)
                    .With("$at", now).With("$sev", DbValues.Enum(severity)).With("$conf", confidence).With("$id", existing.Item1);
                await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                return (existing.Item1, false);
            }
        }
        var id = Guid.CreateVersion7().ToString();
        await using (var next = c.Command("SELECT COALESCE(MAX(CAST(substr(display_key, 5) AS INTEGER)), 0) + 1 FROM findings WHERE project_id = $p AND display_key LIKE 'FND-%'", tx).With("$p", completion.ProjectId))
        {
            var number = await next.ScalarLongAsync(cancellationToken).ConfigureAwait(false);
            var title = finding.Title.Length > 500 ? finding.Title[..500] : finding.Title;
            await using var insert = c.Command("""
                INSERT INTO findings (id, project_id, first_assessment_id, display_key, fingerprint, finding_type, title, description, primary_location,
                  reported_severity, first_seen_at, last_seen_at, asset_id, reported_confidence)
                VALUES ($id, $p, $a, $key, $fp, $type, $title, $desc, $loc, $sev, $at, $at, $asset, $conf)
                """, tx)
                .With("$id", id).With("$p", completion.ProjectId).With("$a", completion.AssessmentId)
                .With("$key", string.Create(CultureInfo.InvariantCulture, $"FND-{number:0000}")).With("$fp", finding.Fingerprint).With("$type", DbValues.Enum(finding.Type))
                .With("$title", title).With("$desc", finding.Description).With("$loc", finding.PrimaryLocation).With("$sev", DbValues.Enum(finding.Severity))
                .With("$at", now).With("$asset", completion.AssetId).With("$conf", finding.Confidence);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await db.AuditAsync(c, tx, clock, "finding.detected", "finding", id, completion.ProjectId,
            new JsonObject { ["source_id"] = completion.SourceId, ["fingerprint"] = finding.Fingerprint }.ToJsonString(), cancellationToken).ConfigureAwait(false);
        return (id, true);
    }

    private static async Task LinkAsync(SqliteConnection c, SqliteTransaction tx, string findingId, string rawId, RawResultDto raw, string rule, string now, CancellationToken cancellationToken)
    {
        await using (var link = c.Command("INSERT INTO finding_raw_results (finding_id, raw_result_id, correlation_rule, linked_at) VALUES ($f, $r, $rule, $at)", tx)
            .With("$f", findingId).With("$r", rawId).With("$rule", rule).With("$at", now))
        {
            await link.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        // Bukti impor: rujukan ke hasil mentah (append-only) yang menyimpan objek asli alat.
        var summary = raw.Snippet ?? raw.Message ?? raw.Title ?? raw.RuleId;
        if (summary is { Length: > 500 })
        {
            summary = summary[..499] + "…";
        }
        var type = raw.Web is not null ? "http_exchange" : "raw_result";
        await using var evidence = c.Command("""
            INSERT INTO finding_evidence (id, finding_id, evidence_type, origin, raw_result_id, media_type, summary, is_sensitive, created_at)
            VALUES ($id, $f, $type, 'import', $r, 'application/json', $s, $sens, $at)
            """, tx)
            .With("$id", Guid.CreateVersion7().ToString()).With("$f", findingId).With("$type", type).With("$r", rawId).With("$s", summary)
            .With("$sens", raw.SecretMasked ? 1 : 0).With("$at", now);
        await evidence.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task MapCweAsync(SqliteConnection c, SqliteTransaction tx, string findingId, IReadOnlyList<int> cwes, string now, CancellationToken cancellationToken)
    {
        await using var hasPrimary = c.Command("SELECT count(*) FROM cwe_mappings WHERE finding_id = $f AND is_primary = 1", tx).With("$f", findingId);
        var primaryTaken = await hasPrimary.ScalarLongAsync(cancellationToken).ConfigureAwait(false) > 0;
        foreach (var cwe in cwes.Where(x => x > 0).Distinct())
        {
            await using var cmd = c.Command("INSERT OR IGNORE INTO cwe_mappings (finding_id, cwe_id, source, is_primary, mapped_at) VALUES ($f, $c, 'tool', $p, $at)", tx)
                .With("$f", findingId).With("$c", cwe).With("$p", primaryTaken ? 0 : 1).With("$at", now);
            if (await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0)
            {
                primaryTaken = true;
            }
        }
    }

    private static async Task MapVulnsAsync(SqliteConnection c, SqliteTransaction tx, string findingId, IReadOnlyList<string> ids, string now, CancellationToken cancellationToken)
    {
        foreach (var external in ids.Distinct(StringComparer.Ordinal))
        {
            var scheme = external.StartsWith("CVE-", StringComparison.Ordinal) ? "CVE" : external.StartsWith("GHSA-", StringComparison.Ordinal) ? "GHSA" : "OSV";
            await using (var insert = c.Command("INSERT OR IGNORE INTO vulnerability_references (id, scheme, external_id) VALUES ($id, $s, $e)", tx)
                .With("$id", Guid.CreateVersion7().ToString()).With("$s", scheme).With("$e", external))
            {
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await using var map = c.Command("""
                INSERT OR IGNORE INTO cve_mappings (finding_id, vuln_ref_id, source, mapped_at)
                SELECT $f, id, 'tool', $at FROM vulnerability_references WHERE scheme = $s AND external_id = $e
                """, tx).With("$f", findingId).With("$at", now).With("$s", scheme).With("$e", external);
            await map.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static string CrossImportRule(FindingType type) => type switch
    {
        FindingType.Dependency => "package_vuln",
        FindingType.Web => "alert_instance",
        _ => "location_cwe",
    };

    private static Severity Stronger(Severity a, Severity b) => (int)a <= (int)b ? a : b;

    private static string? StrongerConfidence(string? a, string? b)
    {
        static int Rank(string? v) => v switch { "high" => 3, "medium" => 2, "low" => 1, _ => 0 };
        return Rank(a) >= Rank(b) ? a : b;
    }
}
