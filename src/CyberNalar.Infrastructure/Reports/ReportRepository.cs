using System.Text.Json;
using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Reports;
using CyberNalar.Domain.Reports;
using CyberNalar.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Reports;

/// <summary>Laporan, versi beku, dan riwayat ekspor (append-only, skema 0004); setiap penulisan diaudit.</summary>
public sealed class ReportRepository(WorkspaceDatabase db, IClock clock) : IReportRepository
{
    private const string SummarySql = """
        SELECT r.id, r.project_id, p.name, r.template, r.title, r.created_at,
               (SELECT count(*) FROM report_versions v WHERE v.report_id = r.id),
               (SELECT max(v.generated_at) FROM report_versions v WHERE v.report_id = r.id)
        FROM reports r JOIN projects p ON p.id = r.project_id
        """;

    public Task<IReadOnlyList<ReportSummary>> ListAsync(string? projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ReportSummary>>(async c =>
        {
            await using var cmd = c.Command(SummarySql + " WHERE $p IS NULL OR r.project_id = $p ORDER BY r.created_at DESC").With("$p", projectId);
            return await cmd.ReadAllAsync(MapSummary, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<ReportSummary?> GetAsync(string reportId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<ReportSummary?>(async c =>
        {
            await using var cmd = c.Command(SummarySql + " WHERE r.id = $id").With("$id", reportId);
            return (await cmd.ReadAllAsync(MapSummary, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        }, cancellationToken);

    public Task CreateAsync(string id, string projectId, string? assessmentId, ReportTemplate template, string title, DateTimeOffset at, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("INSERT INTO reports (id, project_id, assessment_id, template, title, created_by, created_at) VALUES ($id, $p, $a, $t, $ti, $u, $at)", tx)
                .With("$id", id).With("$p", projectId).With("$a", assessmentId).With("$t", DbValues.Enum(template)).With("$ti", title).With("$u", db.OperatorUserId).With("$at", DbValues.Time(at)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject { ["template"] = DbValues.Enum(template), ["title"] = title };
            await db.AuditAsync(c, tx, clock, "report.created", "report", id, projectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IReadOnlyList<ReportVersionView>> VersionsAsync(string reportId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ReportVersionView>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT v.id, v.report_id, v.version_no, v.content_sha256, v.finding_count, u.display_name, v.generated_at, v.customization_json
                FROM report_versions v JOIN users u ON u.id = v.generated_by WHERE v.report_id = $r ORDER BY v.version_no DESC
                """).With("$r", reportId);
            return await cmd.ReadAllAsync(MapVersion, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<(ReportVersionView Version, string ContentJson, string ProjectId)?> GetVersionAsync(string versionId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<(ReportVersionView, string, string)?>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT v.id, v.report_id, v.version_no, v.content_sha256, v.finding_count, u.display_name, v.generated_at, v.customization_json, v.content_json, r.project_id
                FROM report_versions v JOIN users u ON u.id = v.generated_by JOIN reports r ON r.id = v.report_id WHERE v.id = $id
                """).With("$id", versionId);
            var rows = await cmd.ReadAllAsync(r => (MapVersion(r), r.GetString(8), r.GetString(9)), cancellationToken).ConfigureAwait(false);
            return rows.Count == 0 ? null : rows[0];
        }, cancellationToken);

    public Task AddVersionAsync(NewReportVersion version, string projectId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                INSERT INTO report_versions (id, report_id, version_no, customization_json, content_json, content_sha256, finding_count, generated_by, generated_at)
                VALUES ($id, $r, $n, $cu, $co, $sha, $fc, $u, $at)
                """, tx).With("$id", version.Id).With("$r", version.ReportId).With("$n", version.VersionNo).With("$cu", version.CustomizationJson).With("$co", version.ContentJson)
                .With("$sha", version.ContentSha256).With("$fc", version.Items.Count).With("$u", db.OperatorUserId).With("$at", DbValues.Time(version.GeneratedAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            foreach (var item in version.Items)
            {
                await using var it = c.Command("""
                    INSERT INTO report_version_items (version_id, finding_id, section, decision_id, ai_analysis_id) VALUES ($v, $f, $s, $d, $a)
                    """, tx).With("$v", version.Id).With("$f", item.FindingId).With("$s", DbValues.Enum(item.Group)).With("$d", item.DecisionId).With("$a", item.AiAnalysisId);
                await it.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject
            {
                ["version_id"] = version.Id,
                ["version_no"] = version.VersionNo,
                ["content_sha256"] = version.ContentSha256,
                ["validated"] = version.Items.Count(i => i.Group == ReportFindingGroup.Validated),
                ["unverified"] = version.Items.Count(i => i.Group == ReportFindingGroup.Unverified),
                ["rejected"] = version.Items.Count(i => i.Group == ReportFindingGroup.Rejected),
            };
            await db.AuditAsync(c, tx, clock, "report.version_generated", "report", version.ReportId, projectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<ReportExportView>> ExportsAsync(string reportId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ReportExportView>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT e.id, e.version_id, v.version_no, e.format, e.file_path, e.file_sha256, e.size_bytes, u.display_name, e.exported_at
                FROM report_exports e JOIN report_versions v ON v.id = e.version_id JOIN users u ON u.id = e.exported_by
                WHERE v.report_id = $r AND e.format IN ('pdf','docx','json','csv') ORDER BY e.exported_at DESC, e.rowid DESC
                """).With("$r", reportId);
            return await cmd.ReadAllAsync(r => new ReportExportView(r.GetString(0), r.GetString(1), r.GetInt32(2), DbValues.ParseEnum<ReportFormat>(r.GetString(3)),
                r.GetNullableString(4), r.GetNullableString(5), r.GetNullableInt64(6), r.GetString(7), DbValues.ParseTime(r.GetString(8))), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task AddExportAsync(NewReportExport export, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(export);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                INSERT INTO report_exports (id, version_id, format, file_path, file_sha256, size_bytes, redaction_json, exported_by, exported_at)
                VALUES ($id, $v, $f, $p, $sha, $size, $red, $u, $at)
                """, tx).With("$id", export.Id).With("$v", export.VersionId).With("$f", DbValues.Enum(export.Format)).With("$p", export.FilePath).With("$sha", export.FileSha256)
                .With("$size", export.SizeBytes).With("$red", export.RedactionJson).With("$u", db.OperatorUserId).With("$at", DbValues.Time(export.ExportedAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject
            {
                ["version_id"] = export.VersionId,
                ["format"] = DbValues.Enum(export.Format),
                ["file_sha256"] = export.FileSha256,
                ["size_bytes"] = export.SizeBytes,
            };
            await db.AuditAsync(c, tx, clock, "report.exported", "report_version", export.VersionId, export.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static ReportSummary MapSummary(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), DbValues.ParseEnum<ReportTemplate>(r.GetString(3)),
        r.GetString(4), DbValues.ParseTime(r.GetString(5)), r.GetInt32(6), r.IsDBNull(7) ? null : DbValues.ParseTime(r.GetString(7)));

    private static ReportVersionView MapVersion(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetInt32(4), r.GetString(5),
        DbValues.ParseTime(r.GetString(6)), Customization(r.GetString(7)));

    private static ReportCustomization Customization(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ReportCustomization>(json, ReportService.Json) ?? Legacy();
        }
        catch (JsonException)
        {
            return Legacy();
        }

        // Versi dari skema lama tidak menyimpan kustomisasi.
        static ReportCustomization Legacy() => new() { Title = "Previous reports", Sections = ReportCatalog.AllSections };
    }
}

/// <summary>Berkas ekspor disimpan di workspace/exports/&lt;laporan&gt;/v&lt;n&gt;/; tidak pernah ditimpa.</summary>
public sealed class ReportFileStore(WorkspaceDatabase db) : IReportFileStore
{
    public async Task<string> WriteAsync(string reportId, int versionNo, string fileName, byte[] content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var safeName = Path.GetFileName(fileName);
        var relativeDir = Path.Combine("exports", reportId, $"v{versionNo}");
        var dir = db.Layout.Resolve(relativeDir);
        Directory.CreateDirectory(dir);
        var stem = Path.GetFileNameWithoutExtension(safeName);
        var ext = Path.GetExtension(safeName);
        var name = safeName;
        for (var i = 2; File.Exists(Path.Combine(dir, name)); i++)
        {
            name = $"{stem}-{i}{ext}";
        }
        var full = Path.Combine(dir, name);
        await using (var fs = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await fs.WriteAsync(content, cancellationToken).ConfigureAwait(false);
        }
        return Path.Combine(relativeDir, name).Replace('\\', '/');
    }

    public string Resolve(string relativePath) => db.Layout.Resolve(relativePath);
}
