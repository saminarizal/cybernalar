using System.Text.Json;
using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Application.Scans;

public sealed record ScanProgress(string ToolId, string Stage, long Done, long? Total, string Message);

/// <summary>Hasil satu alat: diimpor, tanpa laporan, atau gagal. Angka berasal dari impor nyata.</summary>
public sealed record ScanToolOutcome(string ToolId, string Status, string Message, ImportOutcome? Import, string? Version);

public sealed record ScanPlan(Asset Asset, ScanKind Kind, string Target, IReadOnlyList<string> AllowedHosts, IReadOnlyList<ScannerInfo> Scanners);

public sealed record ScanCommand(string AssessmentId, string AssetId, IReadOnlyList<string> ScannerIds, int MaxDurationMinutes = 10, int RatePerSecond = 5);

/// <summary>Parameter uji ketahanan. Semua dibatasi ulang (clamp) di engine; nilai di sini hanya saran berbatas.</summary>
public sealed record ResilienceOptions(int MaxRps = 50, int DurationSeconds = 120, int StartRps = 5, int StepRps = 10, int StepSeconds = 10, int MaxConcurrency = 50, bool ConnectionProbe = true);

/// <summary>
/// Pemindaian otomatis (ADR-0025): gerbang otorisasi dan cakupan sama dengan impor, izin jaringan per proyek,
/// unduhan alat resmi yang diverifikasi engine, lalu keluaran alat diimpor lewat <see cref="ImportService"/>.
/// </summary>
public sealed class ScanService(
    ImportService imports,
    IScanRepository scans,
    IWorkspaceManager workspaces,
    EngineJobRunner jobs,
    IEngineClient engine,
    IClock clock)
{
    public const string Contract = "1.4";

    public Task<ProjectScanSettings> GetSettingsAsync(string projectId, CancellationToken cancellationToken = default) =>
        scans.GetSettingsAsync(projectId, cancellationToken);

    public Task SaveSettingsAsync(ProjectScanSettings settings, CancellationToken cancellationToken = default) =>
        scans.SaveSettingsAsync(settings, cancellationToken);

    public Task<IReadOnlyList<ScanRunView>> HistoryAsync(string assessmentId, CancellationToken cancellationToken = default) =>
        scans.ListAsync(assessmentId, cancellationToken);

    /// <summary>Memeriksa gerbang dan menentukan target. Melempar <see cref="DomainRuleException"/> bila pemindaian tidak diizinkan.</summary>
    public async Task<ScanPlan> PlanAsync(string assessmentId, string assetId, CancellationToken cancellationToken = default)
    {
        var (assessment, asset, rules) = await imports.ResolveGateAsync(assessmentId, assetId, cancellationToken).ConfigureAwait(false);
        var kind = ScannerCatalog.KindFor(asset.Type)
            ?? throw new DomainRuleException($"{AssessmentCapabilityCatalog.Label(asset.Type)} assets cannot be scanned automatically; import tool reports instead.");
        if (kind == ScanKind.Code)
        {
            if (!Path.IsPathFullyQualified(asset.Locator) || !Directory.Exists(asset.Locator))
            {
                throw new DomainRuleException("The asset location must be an existing folder on this computer to scan it. Edit the asset and set its folder.");
            }
            return new ScanPlan(asset, kind, Path.GetFullPath(asset.Locator), [], ScannerCatalog.For(asset.Type, assessment.Domain));
        }
        var host = WebTargetHost(asset.Locator);
        var hostValue = new ScopeValue(ScopePatternKind.Host, host);
        var urlValue = new ScopeValue(ScopePatternKind.UrlPrefix, asset.Locator);
        var decision = ScopeEvaluator.DecideAll(rules, [hostValue, urlValue]);
        if (decision != ScopeOutcome.InScope)
        {
            throw new DomainRuleException(decision == ScopeOutcome.Excluded
                ? $"{host} matches an exclusion rule of this assessment; it will not be scanned."
                : $"{host} is not covered by an include rule (host or URL prefix) of this assessment; add one before scanning.");
        }
        return new ScanPlan(asset, kind, asset.Locator, [host], ScannerCatalog.For(asset.Type, assessment.Domain));
    }

    public static string WebTargetHost(string locator)
    {
        if (!Uri.TryCreate(locator, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new DomainRuleException("The asset location must be a full http(s) URL without credentials, e.g. https://staging.example.edu/.");
        }
        return uri.IdnHost.ToLowerInvariant();
    }

    public async Task<IReadOnlyList<ManagedToolInfo>> ToolStatusAsync(CancellationToken cancellationToken = default)
    {
        var ws = workspaces.Current ?? throw new DomainRuleException("Open a workspace first.");
        await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);
        var body = await engine.SendJsonAsync(HttpMethod.Get, "v1/tools", null, null, cancellationToken).ConfigureAwait(false);
        return body["managed"]?.Deserialize<List<ManagedToolInfo>>() ?? [];
    }

    /// <summary>Mengunduh dan memverifikasi alat (butuh izin unduhan proyek).</summary>
    public async Task InstallAsync(string projectId, IReadOnlyList<string> scannerIds, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var settings = await scans.GetSettingsAsync(projectId, cancellationToken).ConfigureAwait(false);
        if (!settings.AllowToolData)
        {
            throw new DomainRuleException("Allow tool downloads for this project first; the tools come from their official GitHub releases.");
        }
        var ws = workspaces.Current ?? throw new DomainRuleException("Open a workspace first.");
        await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);
        var payload = new JsonObject { ["scanners"] = new JsonArray(scannerIds.Select(s => (JsonNode)s).ToArray()), ["consent_downloads"] = true };
        var relay = progress is null ? null : new Progress<AiJobProgress>(p => progress.Report(new ScanProgress("install", p.Stage, p.Done, p.Total, "Downloading and verifying tools")));
        await jobs.RunAsync("tools.install", payload, null, relay, cancellationToken, Contract).ConfigureAwait(false);
    }

    /// <summary>Menjalankan alat terpilih satu per satu lalu mengimpor keluarannya.</summary>
    public async Task<IReadOnlyList<ScanToolOutcome>> RunAsync(ScanCommand command, IProgress<ScanProgress>? progress, IProgress<ImportProgress>? importProgress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var plan = await PlanAsync(command.AssessmentId, command.AssetId, cancellationToken).ConfigureAwait(false);
        var selected = plan.Scanners.Where(s => command.ScannerIds.Contains(s.Id)).ToList();
        if (selected.Count == 0)
        {
            throw new DomainRuleException("Choose at least one tool.");
        }
        var settings = await scans.GetSettingsAsync(plan.Asset.ProjectId, cancellationToken).ConfigureAwait(false);
        if (plan.Kind == ScanKind.Web && !settings.AllowTargetNetwork)
        {
            throw new DomainRuleException("Network access to this project's authorized targets is off. Turn it on in the scan settings first.");
        }
        var ws = workspaces.Current ?? throw new DomainRuleException("Open a workspace first.");
        await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);

        var outcomes = new List<ScanToolOutcome>();
        foreach (var scanner in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (scanner.Id == "osv-scanner" && !settings.AllowOsvApi)
            {
                outcomes.Add(new ScanToolOutcome(scanner.Id, "skipped", "Skipped: sending package names to api.osv.dev is not allowed for this project.", null, null));
                continue;
            }
            outcomes.Add(await RunOneAsync(plan, scanner, settings, command, progress, importProgress, cancellationToken).ConfigureAwait(false));
        }
        return outcomes;
    }

    /// <summary>
    /// Uji ketahanan (ADR-0026) terhadap satu aset web dalam cakupan. Butuh izin uji ketahanan proyek.
    /// Circuit breaker, caps, dan durasi dipaksa di engine; di sini hanya meneruskan parameter berbatas.
    /// </summary>
    public async Task<ScanToolOutcome> RunResilienceAsync(string assessmentId, string assetId, ResilienceOptions options,
        IProgress<ScanProgress>? progress, IProgress<ImportProgress>? importProgress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var plan = await PlanAsync(assessmentId, assetId, cancellationToken).ConfigureAwait(false);
        if (plan.Kind != ScanKind.Web)
        {
            throw new DomainRuleException("Resilience testing applies to web application or API assets with a URL.");
        }
        var settings = await scans.GetSettingsAsync(plan.Asset.ProjectId, cancellationToken).ConfigureAwait(false);
        if (!settings.AllowResilience)
        {
            throw new DomainRuleException("Resilience testing generates real load. Turn on this project's resilience-testing permission first.");
        }
        var ws = workspaces.Current ?? throw new DomainRuleException("Open a workspace first.");
        await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);

        var runId = Guid.CreateVersion7().ToString();
        var started = clock.UtcNow;
        await scans.StartAsync(new NewScanRun(runId, plan.Asset.ProjectId, assessmentId, plan.Asset.Id, "resilience", plan.Target, plan.AllowedHosts, started), CancellationToken.None).ConfigureAwait(false);
        var payload = new JsonObject
        {
            ["target"] = new JsonObject { ["url"] = plan.Target },
            ["allowed_hosts"] = new JsonArray(plan.AllowedHosts.Select(h => (JsonNode)h).ToArray()),
            ["network"] = new JsonObject { ["target"] = true },
            ["limits"] = new JsonObject
            {
                ["start_rps"] = Math.Clamp(options.StartRps, 1, options.MaxRps),
                ["step_rps"] = Math.Clamp(options.StepRps, 1, 200),
                ["step_seconds"] = Math.Clamp(options.StepSeconds, 1, 120),
                ["max_rps"] = Math.Clamp(options.MaxRps, 1, 200),
                ["max_concurrency"] = Math.Clamp(options.MaxConcurrency, 1, 200),
                ["duration_s"] = Math.Clamp(options.DurationSeconds, 1, 900),
                ["timeout_s"] = Math.Clamp(options.DurationSeconds + 120, 1, 1200),
            },
            ["connection_probe"] = new JsonObject { ["enabled"] = options.ConnectionProbe },
            ["output_dir"] = $"scans/{runId}",
        };
        var relay = progress is null ? null : new Progress<AiJobProgress>(p => progress.Report(new ScanProgress("resilience", p.Stage, p.Done, p.Total, $"Resilience test: {p.Stage}")));
        ScanRunResult result;
        try
        {
            progress?.Report(new ScanProgress("resilience", "scanning", 0, null, "Resilience test: measuring"));
            var json = await jobs.RunAsync("resilience.run", payload, null, relay, cancellationToken, Contract, runId).ConfigureAwait(false);
            result = json.Deserialize<ScanRunResult>() ?? throw new InvalidDataException("The engine sent an empty resilience result.");
        }
        catch (OperationCanceledException)
        {
            await scans.FinishAsync(new ScanRunFinish(runId, plan.Asset.ProjectId, "cancelled", null, null, null, null, null, "cancelled", clock.UtcNow), CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (EngineProblemException ex)
        {
            var problem = ex.Problem.Describe();
            await scans.FinishAsync(new ScanRunFinish(runId, plan.Asset.ProjectId, "failed", null, null, null, null, null, $"{ex.Problem.Code}: {problem}", clock.UtcNow), CancellationToken.None).ConfigureAwait(false);
            return new ScanToolOutcome("resilience", "failed", problem, null, null);
        }

        ImportOutcome? imported = null;
        var status = "succeeded";
        var message = result.Warnings.Count > 0 ? string.Join(" ", result.Warnings) : "The resilience test produced no report.";
        if (result.Outputs.FirstOrDefault() is { } output)
        {
            var path = Path.Combine(ws.RootPath, output.Path.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                imported = await imports.ImportAsync(new ImportCommand(assessmentId, plan.Asset.Id, path, output.ExpectedFormat, null), importProgress, cancellationToken).ConfigureAwait(false);
                message = $"{Counted.Of(imported.InScopeCount, "finding")} recorded, {Counted.Of(imported.NewFindingCount, "new")}.";
            }
            catch (DomainRuleException ex) when (ex.Message.Contains("already imported", StringComparison.Ordinal))
            {
                status = "unchanged";
                message = "Same result as an earlier resilience test; nothing new.";
            }
            catch (ImportFailedException ex)
            {
                status = "failed";
                message = $"The resilience report could not be imported: {ex.Message}";
            }
        }
        await scans.FinishAsync(new ScanRunFinish(runId, plan.Asset.ProjectId, status == "failed" ? "failed" : "succeeded", "1.0", null,
            result.ExitCode, result.DurationSeconds, imported?.SourceId, status == "failed" ? message : null, clock.UtcNow), CancellationToken.None).ConfigureAwait(false);
        return new ScanToolOutcome("resilience", status, message, imported, "1.0");
    }

    private async Task<ScanToolOutcome> RunOneAsync(ScanPlan plan, ScannerInfo scanner, ProjectScanSettings settings, ScanCommand command,
        IProgress<ScanProgress>? progress, IProgress<ImportProgress>? importProgress, CancellationToken cancellationToken)
    {
        var runId = Guid.CreateVersion7().ToString();
        var started = clock.UtcNow;
        await scans.StartAsync(new NewScanRun(runId, plan.Asset.ProjectId, command.AssessmentId, plan.Asset.Id, scanner.Id, plan.Target, plan.AllowedHosts, started), CancellationToken.None).ConfigureAwait(false);
        var target = new JsonObject();
        target[plan.Kind == ScanKind.Code ? "path" : "url"] = plan.Target;
        var payload = new JsonObject
        {
            ["tool_id"] = scanner.Id,
            ["target"] = target,
            ["allowed_hosts"] = new JsonArray(plan.AllowedHosts.Select(h => (JsonNode)h).ToArray()),
            ["network"] = new JsonObject { ["tool_data"] = settings.AllowToolData, ["osv_api"] = settings.AllowOsvApi, ["target"] = plan.Kind == ScanKind.Web && settings.AllowTargetNetwork },
            ["limits"] = new JsonObject { ["timeout_s"] = 3600, ["max_duration_min"] = Math.Clamp(command.MaxDurationMinutes, 1, 60), ["rate_per_s"] = Math.Clamp(command.RatePerSecond, 1, 20) },
            ["output_dir"] = $"scans/{runId}",
        };
        var relay = progress is null ? null : new Progress<AiJobProgress>(p => progress.Report(new ScanProgress(scanner.Id, p.Stage, p.Done, p.Total, $"{scanner.Name}: {p.Stage}")));
        ScanRunResult result;
        try
        {
            progress?.Report(new ScanProgress(scanner.Id, "scanning", 0, null, $"{scanner.Name}: starting"));
            var json = await jobs.RunAsync("scan.run", payload, null, relay, cancellationToken, Contract, runId).ConfigureAwait(false);
            result = json.Deserialize<ScanRunResult>() ?? throw new InvalidDataException("The engine sent an empty scan result.");
        }
        catch (OperationCanceledException)
        {
            await scans.FinishAsync(new ScanRunFinish(runId, plan.Asset.ProjectId, "cancelled", null, null, null, null, null, "cancelled", clock.UtcNow), CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (EngineProblemException ex)
        {
            var problem = ex.Problem.Describe();
            await scans.FinishAsync(new ScanRunFinish(runId, plan.Asset.ProjectId, "failed", null, null, null, null, null, $"{ex.Problem.Code}: {problem}", clock.UtcNow), CancellationToken.None).ConfigureAwait(false);
            return new ScanToolOutcome(scanner.Id, "failed", problem, null, null);
        }

        ImportOutcome? imported = null;
        var status = "succeeded";
        var message = result.Warnings.Count > 0 ? string.Join(" ", result.Warnings) : "No report was written.";
        if (result.Outputs.FirstOrDefault() is { } output)
        {
            var path = Path.Combine(workspaces.Current!.RootPath, output.Path.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                imported = await imports.ImportAsync(new ImportCommand(command.AssessmentId, plan.Asset.Id, path, output.ExpectedFormat,
                    plan.Kind == ScanKind.Code ? plan.Target : null), importProgress, cancellationToken).ConfigureAwait(false);
                message = $"{Counted.Of(imported.InScopeCount, "result")} in scope, {Counted.Of(imported.NewFindingCount, "new finding")}.";
            }
            catch (DomainRuleException ex) when (ex.Message.Contains("already imported", StringComparison.Ordinal))
            {
                status = "unchanged";
                message = "Same report as an earlier scan; nothing new to import.";
            }
            catch (ImportFailedException ex)
            {
                status = "failed";
                message = $"The report could not be imported: {ex.Message}";
            }
        }
        await scans.FinishAsync(new ScanRunFinish(runId, plan.Asset.ProjectId, status == "failed" ? "failed" : "succeeded", result.Tool.Version, result.Tool.Sha256,
            result.ExitCode, result.DurationSeconds, imported?.SourceId, status == "failed" ? message : null, clock.UtcNow), CancellationToken.None).ConfigureAwait(false);
        return new ScanToolOutcome(scanner.Id, status, message, imported, result.Tool.Version);
    }
}
