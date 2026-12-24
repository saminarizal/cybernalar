using System.Globalization;
using System.Text;
using System.Text.Json;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain;
using CyberNalar.Domain.Findings;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>
/// Kueri manajemen kerentanan: daftar dengan filter, pencarian, urutan, dan pengelompokan; detail,
/// hasil mentah, riwayat, keputusan validasi, dan kandidat duplikat. Semua dari view skema (status terkini).
/// </summary>
public sealed class FindingQueries(WorkspaceDatabase db) : IFindingQueries
{
    private const string PrimaryCwe = "(SELECT min(cwe_id) FROM cwe_mappings m WHERE m.finding_id = f.id AND m.is_primary = 1)";

    private const string SelectItem = """
        SELECT f.id, f.project_id, f.display_key, f.title, f.reported_severity, f.finding_type, f.primary_location,
          (SELECT group_concat('CWE-' || cwe_id, ', ') FROM (SELECT DISTINCT cwe_id FROM cwe_mappings m WHERE m.finding_id = f.id ORDER BY is_primary DESC, cwe_id)),
          (SELECT group_concat(t, ', ') FROM (SELECT DISTINCT COALESCE(p.result_tool, p.tool_name) AS t FROM v_finding_provenance p WHERE p.finding_id = f.id AND COALESCE(p.result_tool, p.tool_name) IS NOT NULL)),
          v.status, h.label,
          -- DEF-QA-05: skor dan peringkat dari peringkat prioritas terakhir yang memuat temuan ini (bukan risk_scores lama).
          (SELECT i.score FROM priority_ranking_items i JOIN priority_rankings pr ON pr.id = i.ranking_id WHERE i.finding_id = f.id ORDER BY pr.created_at DESC, pr.id DESC LIMIT 1),
          ast.name, f.reported_confidence, f.first_seen_at,
          (SELECT count(DISTINCT p.source_id) FROM v_finding_provenance p WHERE p.finding_id = f.id),
          (SELECT d.display_key FROM findings d WHERE d.id = v.duplicate_of_finding_id),
          {GROUP},
          (SELECT t.status FROM remediation_task_findings rtf JOIN remediation_tasks t ON t.id = rtf.task_id WHERE rtf.finding_id = f.id ORDER BY t.updated_at DESC LIMIT 1),
          (SELECT i.rank FROM priority_ranking_items i JOIN priority_rankings pr ON pr.id = i.ranking_id WHERE i.finding_id = f.id ORDER BY pr.created_at DESC, pr.id DESC LIMIT 1),
          (SELECT pr.method FROM priority_ranking_items i JOIN priority_rankings pr ON pr.id = i.ranking_id WHERE i.finding_id = f.id ORDER BY pr.created_at DESC, pr.id DESC LIMIT 1),
          (SELECT pr.created_at FROM priority_ranking_items i JOIN priority_rankings pr ON pr.id = i.ranking_id WHERE i.finding_id = f.id ORDER BY pr.created_at DESC, pr.id DESC LIMIT 1)
        FROM findings f
        JOIN v_finding_current_validation v ON v.finding_id = f.id
        JOIN v_finding_latest_hypothesis h ON h.finding_id = f.id
        LEFT JOIN assets ast ON ast.id = f.asset_id
        """;

    private const string DecidedStatuses = "('confirmed','false_positive','duplicate','risk_accepted','not_applicable','fixed_verified')";

    public Task<FindingPage> ListAsync(FindingQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return db.ReadAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            var where = Where(query, cmd);
            cmd.CommandText = $"SELECT count(*) FROM findings f JOIN v_finding_current_validation v ON v.finding_id = f.id LEFT JOIN assets ast ON ast.id = f.asset_id{where}";
            var total = (int)await cmd.ScalarLongAsync(cancellationToken).ConfigureAwait(false);
            var group = GroupExpression(query.Grouping);
            var order = query.Grouping == FindingGrouping.None ? OrderBy(query.Sort) : $"{GroupOrder(query.Grouping)}, {OrderBy(query.Sort)}";
            cmd.CommandText = $"{SelectItem.Replace("{GROUP}", group, StringComparison.Ordinal)}{where} ORDER BY {order} LIMIT $limit OFFSET $offset";
            cmd.With("$limit", query.Limit).With("$offset", query.Offset);
            var items = await cmd.ReadAllAsync(MapItem, cancellationToken).ConfigureAwait(false);
            return new FindingPage(items, total, query.Offset, query.Limit);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<FindingGroup>> GroupAsync(FindingQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Grouping == FindingGrouping.None)
        {
            return Task.FromResult<IReadOnlyList<FindingGroup>>([]);
        }
        return db.ReadAsync<IReadOnlyList<FindingGroup>>(async c =>
        {
            await using var cmd = c.CreateCommand();
            var where = Where(query, cmd);
            var group = GroupExpression(query.Grouping);
            cmd.CommandText = $"""
                SELECT g, count(*) FROM (SELECT {group} AS g, f.reported_severity, v.status FROM findings f
                  JOIN v_finding_current_validation v ON v.finding_id = f.id LEFT JOIN assets ast ON ast.id = f.asset_id{where})
                GROUP BY g ORDER BY count(*) DESC, g
                """;
            return await cmd.ReadAllAsync(r =>
            {
                var key = r.IsDBNull(0) ? "" : r.GetString(0);
                return new FindingGroup(key, GroupLabel(query.Grouping, key), r.GetInt32(1));
            }, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<FindingDetail?> GetAsync(string findingId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"{SelectItem.Replace("{GROUP}", "''", StringComparison.Ordinal)} WHERE f.id = $id").With("$id", findingId);
            var item = (await cmd.ReadAllAsync(MapItem, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (item is null)
            {
                return null;
            }
            await using var extra = c.Command("SELECT p.name, f.description, f.first_seen_at, f.last_seen_at FROM findings f JOIN projects p ON p.id = f.project_id WHERE f.id = $id").With("$id", findingId);
            var meta = (await extra.ReadAllAsync(r => (r.GetString(0), r.GetNullableString(1), DbValues.ParseTime(r.GetString(2)), DbValues.ParseTime(r.GetString(3))), cancellationToken).ConfigureAwait(false)).Single();
            await using var prov = c.Command("SELECT original_filename, source_sha256, json_pointer, COALESCE(result_tool, tool_name), correlation_rule FROM v_finding_provenance WHERE finding_id = $id ORDER BY linked_at, original_filename, json_pointer").With("$id", findingId);
            var provenance = await prov.ReadAllAsync(r => new ProvenanceItem(r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3), r.GetString(4)), cancellationToken).ConfigureAwait(false);
            await using var vulns = c.Command("SELECT v.external_id FROM cve_mappings m JOIN vulnerability_references v ON v.id = m.vuln_ref_id WHERE m.finding_id = $id ORDER BY v.scheme, v.external_id").With("$id", findingId);
            var vulnIds = await vulns.ReadAllAsync(r => r.GetString(0), cancellationToken).ConfigureAwait(false);
            return new FindingDetail(item, meta.Item1, meta.Item2, meta.Item3, meta.Item4, provenance) { VulnIds = vulnIds };
        }, cancellationToken);

    public Task<IReadOnlyList<RawResultView>> RawResultsAsync(string findingId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<RawResultView>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT r.id, s.id, s.original_filename, s.sha256, s.detected_format, r.json_pointer, COALESCE(r.tool_name, s.tool_name), r.rule_id, r.reported_level,
                  r.reported_severity, r.reported_confidence, r.message, r.location_uri, r.start_line, r.details_json, r.secret_masked, r.scope_decision,
                  fr.correlation_rule, r.raw_sha256, r.created_at
                FROM finding_raw_results fr JOIN raw_results r ON r.id = fr.raw_result_id JOIN assessment_sources s ON s.id = r.source_id
                WHERE fr.finding_id = $id AND fr.unlinked_at IS NULL
                ORDER BY fr.linked_at, s.original_filename, r.json_pointer
                """).With("$id", findingId);
            return await cmd.ReadAllAsync(MapRaw, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IReadOnlyList<ValidationDecisionView>> DecisionsAsync(string findingId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ValidationDecisionView>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT d.id, d.status, d.reason, u.display_name, d.decided_at, d.duplicate_of_finding_id, dup.display_key, d.decision_owner, d.review_due_at,
                  (SELECT count(*) FROM validation_evidence e WHERE e.decision_id = d.id)
                FROM validation_decisions d JOIN users u ON u.id = d.decided_by LEFT JOIN findings dup ON dup.id = d.duplicate_of_finding_id
                WHERE d.finding_id = $id ORDER BY d.decided_at DESC, d.id DESC
                """).With("$id", findingId);
            return await cmd.ReadAllAsync(r => new ValidationDecisionView(r.GetString(0), DbValues.ParseEnum<ValidationStatus>(r.GetString(1)), r.GetString(2), r.GetString(3),
                DbValues.ParseTime(r.GetString(4)), r.GetNullableString(5), r.GetNullableString(6), r.GetNullableString(7),
                r.IsDBNull(8) ? null : DbValues.ParseDate(r.GetString(8)[..10]), r.GetInt32(9)), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IReadOnlyList<FindingHistoryEntry>> HistoryAsync(string findingId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<FindingHistoryEntry>>(async c =>
        {
            var entries = new List<FindingHistoryEntry>();
            await using (var detected = c.Command("""
                SELECT fr.linked_at, fr.correlation_rule, s.original_filename, COALESCE(r.tool_name, s.tool_name), a.name, u.display_name
                FROM finding_raw_results fr JOIN raw_results r ON r.id = fr.raw_result_id JOIN assessment_sources s ON s.id = r.source_id
                JOIN assessments a ON a.id = s.assessment_id JOIN users u ON u.id = s.imported_by
                WHERE fr.finding_id = $id ORDER BY fr.linked_at
                """).With("$id", findingId))
            {
                var rows = await detected.ReadAllAsync(r => (At: DbValues.ParseTime(r.GetString(0)), Rule: r.GetString(1), File: r.GetString(2), Tool: r.GetNullableString(3), Assessment: r.GetString(4), User: r.GetString(5)), cancellationToken).ConfigureAwait(false);
                foreach (var group in rows.GroupBy(r => (r.At, r.File)))
                {
                    var first = group.First();
                    var isFirst = entries.Count == 0;
                    entries.Add(new FindingHistoryEntry(first.At, isFirst ? FindingHistoryKind.Detected : FindingHistoryKind.Correlated,
                        isFirst ? $"Detected by {first.Tool ?? "the tool"}" : $"Reported again by {first.Tool ?? "the tool"}",
                        $"{first.File} · {first.Assessment} · {Counted.Of(group.Count(), "result")} · rule {string.Join(", ", group.Select(g => g.Rule).Distinct())}", first.User));
                }
            }
            foreach (var d in await DecisionsAsync(findingId, cancellationToken).ConfigureAwait(false))
            {
                var detail = d.Reason + (d.DuplicateOfKey is null ? "" : $" · duplicate of {d.DuplicateOfKey}")
                    + (d.ReviewOn is null ? "" : string.Create(CultureInfo.InvariantCulture, $" · review {d.ReviewOn:yyyy-MM-dd}"));
                entries.Add(new FindingHistoryEntry(d.DecidedAt, FindingHistoryKind.Validation, $"Validation: {ValidationPolicy.Label(d.Status)}", detail, d.DecidedBy));
            }
            await using (var evidence = c.Command("""
                SELECT e.created_at, e.evidence_type, e.summary, u.display_name FROM finding_evidence e LEFT JOIN users u ON u.id = e.created_by
                WHERE e.finding_id = $id AND e.origin = 'analyst' ORDER BY e.created_at
                """).With("$id", findingId))
            {
                var rows = await evidence.ReadAllAsync(r => new FindingHistoryEntry(DbValues.ParseTime(r.GetString(0)), FindingHistoryKind.Evidence,
                    r.GetString(1) == "note" ? "Evidence note added" : "Evidence attachment added", r.GetNullableString(2), r.GetNullableString(3)), cancellationToken).ConfigureAwait(false);
                entries.AddRange(rows);
            }
            return entries.OrderByDescending(e => e.At).ToList();
        }, cancellationToken);

    public Task<IReadOnlyList<DuplicateCandidate>> DuplicateCandidatesAsync(string findingId, int limit, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<DuplicateCandidate>>(async c =>
        {
            // Kandidat: ID kerentanan yang sama, atau CWE dan berkas/URL yang sama, di proyek yang sama (aset boleh berbeda).
            await using var cmd = c.Command("""
                WITH me AS (SELECT id, project_id, primary_location FROM findings WHERE id = $id)
                SELECT o.id, o.display_key, o.title, ast.name, v.status,
                  CASE WHEN EXISTS (SELECT 1 FROM cve_mappings a JOIN cve_mappings b ON a.vuln_ref_id = b.vuln_ref_id WHERE a.finding_id = me.id AND b.finding_id = o.id)
                       THEN 'ID kerentanan sama' ELSE 'CWE dan lokasi sama' END
                FROM me JOIN findings o ON o.project_id = me.project_id AND o.id <> me.id
                JOIN v_finding_current_validation v ON v.finding_id = o.id
                LEFT JOIN assets ast ON ast.id = o.asset_id
                WHERE v.status <> 'duplicate' AND (
                  EXISTS (SELECT 1 FROM cve_mappings a JOIN cve_mappings b ON a.vuln_ref_id = b.vuln_ref_id WHERE a.finding_id = me.id AND b.finding_id = o.id)
                  OR (EXISTS (SELECT 1 FROM cwe_mappings a JOIN cwe_mappings b ON a.cwe_id = b.cwe_id WHERE a.finding_id = me.id AND b.finding_id = o.id)
                      AND rtrim(o.primary_location, '0123456789:') = rtrim(me.primary_location, '0123456789:')))
                ORDER BY o.first_seen_at LIMIT $limit
                """).With("$id", findingId).With("$limit", limit);
            return await cmd.ReadAllAsync(r => new DuplicateCandidate(r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3), r.GetString(5),
                DbValues.ParseEnum<ValidationStatus>(r.GetString(4))), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IReadOnlyList<string>> ToolsAsync(string? projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<string>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT DISTINCT COALESCE(p.result_tool, p.tool_name) FROM v_finding_provenance p JOIN findings f ON f.id = p.finding_id
                WHERE ($p IS NULL OR f.project_id = $p) AND COALESCE(p.result_tool, p.tool_name) IS NOT NULL ORDER BY 1
                """).With("$p", projectId);
            return await cmd.ReadAllAsync(r => r.GetString(0), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    internal static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static string Where(FindingQuery query, SqliteCommand cmd)
    {
        var where = new StringBuilder(" WHERE 1 = 1");
        if (query.ProjectId is not null)
        {
            where.Append(" AND f.project_id = $p");
            cmd.With("$p", query.ProjectId);
        }
        if (query.AssessmentId is not null)
        {
            where.Append(" AND EXISTS (SELECT 1 FROM v_finding_provenance pa WHERE pa.finding_id = f.id AND pa.assessment_id = $assess)");
            cmd.With("$assess", query.AssessmentId);
        }
        if (query.AssetId is not null)
        {
            where.Append(" AND f.asset_id = $asset");
            cmd.With("$asset", query.AssetId);
        }
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            where.Append("""
                 AND (f.title LIKE $q ESCAPE '\' OR f.display_key LIKE $q ESCAPE '\' OR f.primary_location LIKE $q ESCAPE '\' OR f.description LIKE $q ESCAPE '\'
                   OR EXISTS (SELECT 1 FROM cve_mappings cm JOIN vulnerability_references vr ON vr.id = cm.vuln_ref_id WHERE cm.finding_id = f.id AND vr.external_id LIKE $q ESCAPE '\')
                   OR EXISTS (SELECT 1 FROM cwe_mappings wm WHERE wm.finding_id = f.id AND ('CWE-' || wm.cwe_id) LIKE $q ESCAPE '\'))
                """);
            cmd.With("$q", "%" + Escape(query.Text.Trim()) + "%");
        }
        AppendIn(where, cmd, "f.reported_severity", "$s", query.Severities.Select(DbValues.Enum).ToList());
        AppendIn(where, cmd, "f.finding_type", "$t", query.Types.Select(DbValues.Enum).ToList());
        if (query.Validation is { } status)
        {
            where.Append(" AND v.status = $v");
            cmd.With("$v", DbValues.Enum(status));
        }
        if (query.Origin == FindingOrigin.ScannerReported)
        {
            where.Append(" AND v.status NOT IN ").Append(DecidedStatuses);
        }
        else if (query.Origin == FindingOrigin.HumanValidated)
        {
            where.Append(" AND v.status IN ").Append(DecidedStatuses);
        }
        if (!string.IsNullOrWhiteSpace(query.Tool))
        {
            where.Append(" AND EXISTS (SELECT 1 FROM v_finding_provenance pt WHERE pt.finding_id = f.id AND COALESCE(pt.result_tool, pt.tool_name) = $tool)");
            cmd.With("$tool", query.Tool);
        }
        if (query.Cwe is { } cwe)
        {
            where.Append(" AND EXISTS (SELECT 1 FROM cwe_mappings cw WHERE cw.finding_id = f.id AND cw.cwe_id = $cwe)");
            cmd.With("$cwe", cwe);
        }
        return where.ToString();
    }

    private static void AppendIn(StringBuilder where, SqliteCommand cmd, string column, string prefix, IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            return;
        }
        var names = values.Select((v, i) => (Name: $"{prefix}{i}", Value: v)).ToList();
        where.Append(" AND ").Append(column).Append(" IN (").Append(string.Join(", ", names.Select(n => n.Name))).Append(')');
        foreach (var (name, value) in names)
        {
            cmd.With(name, value);
        }
    }

    private const string SeverityRank = "CASE f.reported_severity WHEN 'critical' THEN 0 WHEN 'high' THEN 1 WHEN 'medium' THEN 2 WHEN 'low' THEN 3 WHEN 'info' THEN 4 ELSE 5 END";

    private static string OrderBy(FindingSort sort) => sort switch
    {
        FindingSort.DetectedNewest => "f.first_seen_at DESC, f.display_key DESC",
        FindingSort.DetectedOldest => "f.first_seen_at ASC, f.display_key ASC",
        FindingSort.TitleAsc => "f.title COLLATE NOCASE ASC, f.display_key",
        FindingSort.ValidationStatus => $"v.status, {SeverityRank}, f.display_key",
        _ => $"{SeverityRank}, f.last_seen_at DESC, f.display_key",
    };

    private static string GroupExpression(FindingGrouping grouping) => grouping switch
    {
        FindingGrouping.Severity => "f.reported_severity",
        FindingGrouping.Type => "f.finding_type",
        FindingGrouping.Validation => "v.status",
        FindingGrouping.Asset => "COALESCE(ast.name, '')",
        FindingGrouping.Cwe => $"COALESCE('CWE-' || {PrimaryCwe}, '')",
        FindingGrouping.Tool => "COALESCE((SELECT min(COALESCE(p.result_tool, p.tool_name)) FROM v_finding_provenance p WHERE p.finding_id = f.id), '')",
        _ => "''",
    };

    private static string GroupOrder(FindingGrouping grouping) => grouping switch
    {
        FindingGrouping.Severity => SeverityRank,
        _ => $"{GroupExpression(grouping)} COLLATE NOCASE",
    };

    private static string GroupLabel(FindingGrouping grouping, string key)
    {
        if (key.Length == 0)
        {
            return grouping switch
            {
                FindingGrouping.Asset => "No asset",
                FindingGrouping.Cwe => "No CWE",
                FindingGrouping.Tool => "No tool",
                _ => "—",
            };
        }
        return grouping switch
        {
            FindingGrouping.Severity => SeverityLabel(DbValues.ParseEnum<Severity>(key)),
            FindingGrouping.Type => TypeLabel(DbValues.ParseEnum<FindingType>(key)),
            FindingGrouping.Validation => ValidationPolicy.Label(DbValues.ParseEnum<ValidationStatus>(key)),
            _ => key,
        };
    }

    internal static string SeverityLabel(Severity severity) => severity switch
    {
        Severity.Critical => "Critical",
        Severity.High => "High",
        Severity.Medium => "Medium",
        Severity.Low => "Low",
        Severity.Info => "Info",
        _ => "No severity",
    };

    internal static string TypeLabel(FindingType type) => type switch
    {
        FindingType.Code => "Code (static)",
        FindingType.Web => "Web/API (dynamic)",
        FindingType.Dependency => "Dependencies",
        FindingType.DesktopArtifact => "Desktop artifact",
        FindingType.Configuration => "Configuration",
        _ => type.ToString(),
    };

    private static FindingListItem MapItem(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), DbValues.ParseEnum<Severity>(r.GetString(4)), DbValues.ParseEnum<FindingType>(r.GetString(5)),
        r.GetNullableString(6), r.GetNullableString(7) ?? "—", r.GetNullableString(8) ?? "—", DbValues.ParseEnum<ValidationStatus>(r.GetString(9)),
        r.IsDBNull(10) ? null : DbValues.ParseEnum<HypothesisLabel>(r.GetString(10)), r.IsDBNull(11) ? null : r.GetDouble(11))
    {
        AssetName = r.GetNullableString(12),
        ReportedConfidence = r.GetNullableString(13),
        FirstSeenAt = DbValues.ParseTime(r.GetString(14)),
        SourceCount = r.GetInt32(15),
        DuplicateOfKey = r.GetNullableString(16),
        GroupKey = r.IsDBNull(17) ? "" : r.GetString(17),
        RemediationStatus = r.GetNullableString(18),
        PriorityRank = r.IsDBNull(19) ? null : r.GetInt32(19),
        PriorityMethod = r.GetNullableString(20),
        PriorityAt = r.IsDBNull(21) ? null : DbValues.ParseTime(r.GetString(21)),
    };

    private static RawResultView MapRaw(SqliteDataReader r)
    {
        string? snippet = null, help = null, package = null, web = null;
        IReadOnlyList<string> vulns = [];
        IReadOnlyList<int> cwes = [];
        if (!r.IsDBNull(14))
        {
            using var doc = JsonDocument.Parse(r.GetString(14));
            var d = doc.RootElement;
            snippet = Str(d, "snippet");
            help = Str(d, "help_uri");
            if (d.TryGetProperty("package", out var p) && p.ValueKind == JsonValueKind.Object)
            {
                var fixedVersion = Str(p, "fixed_version");
                package = $"{Str(p, "ecosystem") ?? "?"} · {Str(p, "name")}@{Str(p, "version") ?? "?"}" + (fixedVersion is null ? "" : $" → fix {fixedVersion}");
            }
            if (d.TryGetProperty("web", out var w) && w.ValueKind == JsonValueKind.Object)
            {
                var param = Str(w, "param");
                web = $"{Str(w, "method") ?? "?"} {Str(w, "url")}" + (param is null ? "" : $" · parameter {param}");
            }
            if (d.TryGetProperty("vuln_ids", out var v) && v.ValueKind == JsonValueKind.Array)
            {
                vulns = v.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
            }
            if (d.TryGetProperty("cwe_ids", out var c) && c.ValueKind == JsonValueKind.Array)
            {
                cwes = c.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToList();
            }
        }
        var uri = r.GetNullableString(12);
        var location = uri is null ? null : r.IsDBNull(13) ? uri : string.Create(CultureInfo.InvariantCulture, $"{uri}:{r.GetInt64(13)}");
        return new RawResultView(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetNullableString(4), r.GetString(5), r.GetNullableString(6),
            r.GetNullableString(7), r.GetNullableString(8), DbValues.ParseEnum<Severity>(r.GetString(9)), r.GetNullableString(10), r.GetNullableString(11), location,
            snippet, help, package, web, vulns, cwes, r.GetInt64(15) == 1, r.GetString(16), r.GetString(17), r.GetString(18), DbValues.ParseTime(r.GetString(19)));
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

