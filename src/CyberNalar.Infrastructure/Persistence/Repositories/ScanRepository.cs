using System.Text.Json;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Scans;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>Izin jaringan per proyek dan catatan proses alat (migrasi 0006, ADR-0025).</summary>
public sealed class ScanRepository(WorkspaceDatabase db, IClock clock) : IScanRepository
{
    public Task<ProjectScanSettings> GetSettingsAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command("SELECT allow_target_network, allow_tool_data, allow_osv_api, allow_resilience FROM project_scan_settings WHERE project_id = $p").With("$p", projectId);
            var rows = await cmd.ReadAllAsync(r => new ProjectScanSettings(projectId, r.GetInt64(0) == 1, r.GetInt64(1) == 1, r.GetInt64(2) == 1, r.GetInt64(3) == 1), cancellationToken).ConfigureAwait(false);
            return rows.Count == 0 ? ProjectScanSettings.Default(projectId) : rows[0];
        }, cancellationToken);

    public Task SaveSettingsAsync(ProjectScanSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                INSERT INTO project_scan_settings (project_id, allow_target_network, allow_tool_data, allow_osv_api, allow_resilience, updated_by, updated_at)
                VALUES ($p, $n, $d, $o, $r, $u, $t)
                ON CONFLICT(project_id) DO UPDATE SET allow_target_network = excluded.allow_target_network, allow_tool_data = excluded.allow_tool_data,
                  allow_osv_api = excluded.allow_osv_api, allow_resilience = excluded.allow_resilience, updated_by = excluded.updated_by, updated_at = excluded.updated_at
                """, tx)
                .With("$p", settings.ProjectId).With("$n", settings.AllowTargetNetwork ? 1 : 0).With("$d", settings.AllowToolData ? 1 : 0)
                .With("$o", settings.AllowOsvApi ? 1 : 0).With("$r", settings.AllowResilience ? 1 : 0).With("$u", db.OperatorUserId).With("$t", DbValues.Time(clock.UtcNow)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = JsonSerializer.Serialize(new { target_network = settings.AllowTargetNetwork, tool_data = settings.AllowToolData, osv_api = settings.AllowOsvApi, resilience = settings.AllowResilience });
            await db.AuditAsync(c, tx, clock, "scan.settings_changed", "project", settings.ProjectId, settings.ProjectId, details, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task StartAsync(NewScanRun run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        return db.WriteAsync(async (c, tx) =>
        {
            var hosts = JsonSerializer.Serialize(run.NetworkHosts);
            await using (var cmd = c.Command("""
                INSERT INTO scan_runs (id, project_id, assessment_id, asset_id, tool_id, target, network_hosts_json, status, started_by, started_at)
                VALUES ($id, $p, $a, $as, $t, $tg, $h, 'running', $u, $at)
                """, tx)
                .With("$id", run.Id).With("$p", run.ProjectId).With("$a", run.AssessmentId).With("$as", run.AssetId).With("$t", run.ToolId)
                .With("$tg", run.Target).With("$h", hosts).With("$u", db.OperatorUserId).With("$at", DbValues.Time(run.StartedAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = JsonSerializer.Serialize(new { tool = run.ToolId, assessment_id = run.AssessmentId, asset_id = run.AssetId, target = run.Target, network_hosts = run.NetworkHosts });
            await db.AuditAsync(c, tx, clock, "scan.started", "scan_run", run.Id, run.ProjectId, details, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task FinishAsync(ScanRunFinish finish, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(finish);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                UPDATE scan_runs SET status = $s, tool_version = $v, tool_sha256 = $h, exit_code = $e, duration_s = $d, source_id = $src,
                  failure_reason = $f, finished_at = $at WHERE id = $id
                """, tx)
                .With("$id", finish.Id).With("$s", finish.Status).With("$v", finish.ToolVersion).With("$h", finish.ToolSha256).With("$e", finish.ExitCode)
                .With("$d", finish.DurationSeconds).With("$src", finish.SourceId).With("$f", finish.FailureReason).With("$at", DbValues.Time(finish.FinishedAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = JsonSerializer.Serialize(new { status = finish.Status, tool_version = finish.ToolVersion, tool_sha256 = finish.ToolSha256, exit_code = finish.ExitCode, source_id = finish.SourceId });
            await db.AuditAsync(c, tx, clock, "scan.finished", "scan_run", finish.Id, finish.ProjectId, details, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<ScanRunView>> ListAsync(string assessmentId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ScanRunView>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT id, tool_id, target, status, tool_version, exit_code, duration_s, failure_reason, started_at, finished_at
                FROM scan_runs WHERE assessment_id = $a ORDER BY started_at DESC
                """).With("$a", assessmentId);
            return await cmd.ReadAllAsync(Map, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    private static ScanRunView Map(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetNullableString(4),
        r.IsDBNull(5) ? null : r.GetInt32(5), r.IsDBNull(6) ? null : r.GetDouble(6), r.GetNullableString(7), DbValues.ParseTime(r.GetString(8)),
        r.GetNullableString(9) is { } f ? DbValues.ParseTime(f) : null);
}
