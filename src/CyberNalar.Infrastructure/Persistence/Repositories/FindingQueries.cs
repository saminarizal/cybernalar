using System.Text;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Findings;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>Kueri temuan dengan status validasi terkini dan hipotesis terbaru dari view skema.</summary>
public sealed class FindingQueries(WorkspaceDatabase db) : IFindingQueries
{
    private const string SelectItem = """
        SELECT f.id, f.project_id, f.display_key, f.title, f.reported_severity, f.finding_type, f.primary_location,
          (SELECT group_concat('CWE-' || cwe_id, ', ') FROM (SELECT DISTINCT cwe_id FROM cwe_mappings m WHERE m.finding_id = f.id ORDER BY is_primary DESC, cwe_id)),
          (SELECT group_concat(tool_name, ', ') FROM (SELECT DISTINCT p.tool_name FROM v_finding_provenance p WHERE p.finding_id = f.id AND p.tool_name IS NOT NULL)),
          v.status, h.label,
          (SELECT score FROM risk_scores rs WHERE rs.finding_id = f.id ORDER BY rs.computed_at DESC LIMIT 1)
        FROM findings f
        JOIN v_finding_current_validation v ON v.finding_id = f.id
        JOIN v_finding_latest_hypothesis h ON h.finding_id = f.id
        """;

    public Task<FindingPage> ListAsync(FindingQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return db.ReadAsync(async c =>
        {
            var where = new StringBuilder(" WHERE 1 = 1");
            await using var cmd = c.CreateCommand();
            if (query.ProjectId is not null)
            {
                where.Append(" AND f.project_id = $p");
                cmd.With("$p", query.ProjectId);
            }
            if (!string.IsNullOrWhiteSpace(query.Text))
            {
                where.Append(" AND (f.title LIKE $q ESCAPE '\\' OR f.display_key LIKE $q ESCAPE '\\' OR f.primary_location LIKE $q ESCAPE '\\')");
                cmd.With("$q", "%" + Escape(query.Text.Trim()) + "%");
            }
            if (query.Severities.Count > 0)
            {
                var names = query.Severities.Select((s, i) => (Name: $"$s{i}", Value: DbValues.Enum(s))).ToList();
                where.Append(" AND f.reported_severity IN (").Append(string.Join(", ", names.Select(n => n.Name))).Append(')');
                foreach (var (name, value) in names)
                {
                    cmd.With(name, value);
                }
            }
            if (query.Validation is { } status)
            {
                where.Append(" AND v.status = $v");
                cmd.With("$v", DbValues.Enum(status));
            }
            cmd.CommandText = $"SELECT count(*) FROM findings f JOIN v_finding_current_validation v ON v.finding_id = f.id{where}";
            var total = (int)await cmd.ScalarLongAsync(cancellationToken).ConfigureAwait(false);
            cmd.CommandText = $"{SelectItem}{where} ORDER BY CASE f.reported_severity WHEN 'critical' THEN 0 WHEN 'high' THEN 1 WHEN 'medium' THEN 2 WHEN 'low' THEN 3 WHEN 'info' THEN 4 ELSE 5 END, f.last_seen_at DESC LIMIT $limit OFFSET $offset";
            cmd.With("$limit", query.Limit).With("$offset", query.Offset);
            var items = await cmd.ReadAllAsync(MapItem, cancellationToken).ConfigureAwait(false);
            return new FindingPage(items, total, query.Offset, query.Limit);
        }, cancellationToken);
    }

    public Task<FindingDetail?> GetAsync(string findingId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"{SelectItem} WHERE f.id = $id").With("$id", findingId);
            var item = (await cmd.ReadAllAsync(MapItem, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (item is null)
            {
                return null;
            }
            await using var extra = c.Command("SELECT p.name, f.description, f.first_seen_at, f.last_seen_at FROM findings f JOIN projects p ON p.id = f.project_id WHERE f.id = $id").With("$id", findingId);
            var meta = (await extra.ReadAllAsync(r => (r.GetString(0), r.GetNullableString(1), DbValues.ParseTime(r.GetString(2)), DbValues.ParseTime(r.GetString(3))), cancellationToken).ConfigureAwait(false)).Single();
            await using var prov = c.Command("SELECT original_filename, source_sha256, json_pointer, tool_name, correlation_rule FROM v_finding_provenance WHERE finding_id = $id ORDER BY original_filename, json_pointer").With("$id", findingId);
            var provenance = await prov.ReadAllAsync(r => new ProvenanceItem(r.GetString(0), r.GetString(1), r.GetString(2), r.GetNullableString(3), r.GetString(4)), cancellationToken).ConfigureAwait(false);
            return new FindingDetail(item, meta.Item1, meta.Item2, meta.Item3, meta.Item4, provenance);
        }, cancellationToken);

    internal static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static FindingListItem MapItem(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), DbValues.ParseEnum<Severity>(r.GetString(4)), DbValues.ParseEnum<FindingType>(r.GetString(5)),
        r.GetNullableString(6), r.GetNullableString(7) ?? "—", r.GetNullableString(8) ?? "—", DbValues.ParseEnum<ValidationStatus>(r.GetString(9)),
        r.IsDBNull(10) ? null : DbValues.ParseEnum<HypothesisLabel>(r.GetString(10)), r.IsDBNull(11) ? null : (int)Math.Round(r.GetDouble(11)));
}
