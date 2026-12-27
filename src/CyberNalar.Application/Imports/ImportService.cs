using System.Security.Cryptography;
using System.Text.Json;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Imports;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Application.Imports;

/// <param name="PathBase">Akar proyek saat alat dijalankan, untuk membuang prefiks path absolut. Kosong: dari lokator aset.</param>
public sealed record ImportCommand(string AssessmentId, string AssetId, string FilePath, string ExpectedFormat = "auto", string? PathBase = null);

/// <summary>Tahap impor untuk UI: reading, validating, normalizing, correlating (engine) lalu saving (.NET).</summary>
public sealed record ImportProgress(string Stage, int Done, int? Total);

/// <summary>
/// Use case impor laporan alat (ADR-0002, ADR-0019): memeriksa otorisasi dan cakupan, menyalin berkas
/// ke workspace, meminta engine mem-parsing, lalu menyimpan hasil dalam satu transaksi.
/// Tidak ada pemindaian dan tidak ada lalu lintas jaringan ke target.
/// </summary>
public sealed class ImportService(
    IAssessmentRepository assessments,
    IAssetRepository assets,
    IAuthorizationRepository authorizations,
    IScopeRuleRepository scopes,
    ProjectService projects,
    IContentStore contentStore,
    IImportRepository imports,
    IWorkspaceManager workspaces,
    IEngineHost engineHost,
    IEngineClient engine,
    IClock clock,
    IDataChangeNotifier changes)
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

    public Task<IReadOnlyList<ImportSourceSummary>> HistoryAsync(string? projectId, string? assessmentId, CancellationToken cancellationToken = default) =>
        imports.ListSourcesAsync(projectId, assessmentId, cancellationToken);

    /// <summary>Memeriksa prasyarat impor tanpa menyalin berkas: otorisasi aktif, aset cocok, dan aturan cakupan.</summary>
    public async Task<ImportReadiness> CheckReadinessAsync(string assessmentId, string assetId, CancellationToken cancellationToken = default)
    {
        var (assessment, asset, rules) = await ResolveAsync(assessmentId, assetId, cancellationToken).ConfigureAwait(false);
        return new ImportReadiness(assessment, asset, rules.Count(r => r.RuleType == ScopeRuleType.Include), rules.Count(r => r.RuleType == ScopeRuleType.Exclude));
    }

    public async Task<ImportOutcome> ImportAsync(ImportCommand command, IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!ImportFormats.IsAccepted(command.ExpectedFormat))
        {
            throw new DomainRuleException("Unknown report format.");
        }
        var (assessment, asset, rules) = await ResolveAsync(command.AssessmentId, command.AssetId, cancellationToken).ConfigureAwait(false);
        var file = new FileInfo(command.FilePath);
        if (!file.Exists)
        {
            throw new DomainRuleException("Report file not found.");
        }
        if (file.Length == 0 || file.Length > ImportLimits.Default.MaxBytes)
        {
            throw new DomainRuleException($"The file size must be between 1 byte and {ImportLimits.Default.MaxBytes / (1024 * 1024)} MB.");
        }
        var workspace = workspaces.Current ?? throw new DomainRuleException("Open a workspace before importing.");

        progress?.Report(new ImportProgress("copying", 0, null));
        var stored = await contentStore.ImportAsync(file.FullName, "imports", cancellationToken).ConfigureAwait(false);
        if (await imports.FindActiveDuplicateAsync(assessment.Id, stored.Sha256, cancellationToken).ConfigureAwait(false) is { } duplicate)
        {
            throw new DomainRuleException($"The same file (SHA-256 {stored.Sha256[..12]}…) was already imported into this assessment as \"{duplicate.OriginalFilename}\".");
        }

        var handshake = await EnsureEngineAsync(cancellationToken).ConfigureAwait(false);
        await engine.SetWorkspaceAsync(workspace.RootPath, cancellationToken).ConfigureAwait(false);

        var jobId = Guid.CreateVersion7().ToString();
        var request = new EngineImportJobRequest(EngineContract.Version, jobId, "import.parse",
            new ImportParsePayload(stored.RelativePath, stored.Sha256, command.ExpectedFormat, ImportLimits.Default, PathBases(command, asset)));
        var requestSha = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, EngineImportJsonContext.Default.EngineImportJobRequest)));
        var sourceId = Guid.CreateVersion7().ToString();
        await imports.CreateSourceAsync(new NewImportSource(sourceId, jobId, assessment.Id, assessment.ProjectId, asset.Id,
            stored with { OriginalName = file.Name }, handshake.Version, requestSha, clock.UtcNow), cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("assessment", assessment.ProjectId));

        ImportParseResult result;
        try
        {
            result = await RunJobAsync(request, sourceId, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await CancelQuietlyAsync(jobId).ConfigureAwait(false);
            await imports.FailAsync(sourceId, jobId, assessment.ProjectId, cancelled: true, "cancelled", "Import cancelled by the user.", clock.UtcNow, CancellationToken.None).ConfigureAwait(false);
            changes.Publish(new DataChange("assessment", assessment.ProjectId));
            throw;
        }
        catch (EngineProblemException ex)
        {
            await imports.FailAsync(sourceId, jobId, assessment.ProjectId, cancelled: ex.Problem.Code == "cancelled", ex.Problem.Code, ex.Problem.Describe(), clock.UtcNow, CancellationToken.None).ConfigureAwait(false);
            changes.Publish(new DataChange("assessment", assessment.ProjectId));
            throw new ImportFailedException(ex.Problem.Code, ex.Problem.Describe());
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidDataException)
        {
            await imports.FailAsync(sourceId, jobId, assessment.ProjectId, cancelled: false, "internal", "The engine cannot be reached or its result cannot be read.", clock.UtcNow, CancellationToken.None).ConfigureAwait(false);
            changes.Publish(new DataChange("assessment", assessment.ProjectId));
            throw new ImportFailedException("internal", "The engine cannot be reached or its result cannot be read.");
        }

        progress?.Report(new ImportProgress("saving", 0, result.RawResults.Count));
        var plan = ImportPlanner.Plan(result, asset, rules);
        var outcome = await imports.CompleteAsync(new ImportCompletion(sourceId, jobId, assessment.Id, assessment.ProjectId, asset.Id,
            result.Source, plan, result.Warnings, clock.UtcNow), CancellationToken.None).ConfigureAwait(false);
        changes.Publish(new DataChange("finding", assessment.ProjectId));
        changes.Publish(new DataChange("assessment", assessment.ProjectId));
        return outcome;
    }

    /// <summary>Gerbang yang sama dengan impor: asesmen aktif, otorisasi aktif, dan aturan "include" untuk aset (dipakai pemindaian otomatis, ADR-0025).</summary>
    public Task<(Assessment Assessment, Asset Asset, IReadOnlyList<ScopeRule> Rules)> ResolveGateAsync(string assessmentId, string assetId, CancellationToken cancellationToken = default) =>
        ResolveAsync(assessmentId, assetId, cancellationToken);

    private async Task<(Assessment Assessment, Asset Asset, IReadOnlyList<ScopeRule> Rules)> ResolveAsync(string assessmentId, string assetId, CancellationToken cancellationToken)
    {
        var assessment = await assessments.GetAsync(assessmentId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Assessment not found.");
        if (assessment.Status == AssessmentStatus.Archived)
        {
            throw new DomainRuleException("Archived assessments do not accept new imports.");
        }
        var project = await projects.RequireAsync(assessment.ProjectId, cancellationToken).ConfigureAwait(false);
        project.EnsureActive();
        var asset = await assets.GetAsync(assetId, cancellationToken).ConfigureAwait(false);
        if (asset is null || asset.ProjectId != project.Id)
        {
            throw new DomainRuleException("Asset not found in this project.");
        }
        if (assessment.Domain != AssessmentDomain.Mixed && !AssessmentCapabilityCatalog.For(asset.Type).Any(c => (int)c.Type == (int)assessment.Domain))
        {
            throw new DomainRuleException($"{AssessmentTypeNames.Label(assessment.Domain)} does not apply to {AssessmentCapabilityCatalog.Label(asset.Type)} assets.");
        }
        var today = clock.Today;
        var auths = (await authorizations.ListByProjectAsync(project.Id, cancellationToken).ConfigureAwait(false))
            .Where(a => a.Allows(assessment.Domain, today)).ToDictionary(a => a.Id, StringComparer.Ordinal);
        if (auths.Count == 0)
        {
            throw new DomainRuleException($"No active authorization permits {AssessmentTypeNames.Label(assessment.Domain)} today. Import rejected.");
        }
        var rules = (await scopes.ListForAssessmentAsync(assessment.Id, cancellationToken).ConfigureAwait(false))
            .Where(r => auths.ContainsKey(r.AuthorizationId) && (r.AssetId is null || r.AssetId == asset.Id)).ToList();
        if (!rules.Any(r => r.RuleType == ScopeRuleType.Include))
        {
            throw new DomainRuleException("This assessment has no \"include\" scope rule that applies to that asset under the active authorization. Add a scope rule before importing.");
        }
        return (assessment, asset, rules);
    }

    private async Task<EngineHandshake> EnsureEngineAsync(CancellationToken cancellationToken)
    {
        if (engineHost.State == EngineState.NotConfigured)
        {
            throw new ImportFailedException("model_unavailable", "The local AI Engine is not configured; importing requires the engine to parse reports.");
        }
        if (engineHost.State == EngineState.Running && engineHost.Connection is { } running)
        {
            return running;
        }
        return await engineHost.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<ImportParseResult> RunJobAsync(EngineImportJobRequest request, string sourceId, IProgress<ImportProgress>? progress, CancellationToken cancellationToken)
    {
        var status = await engine.SubmitImportAsync(request, cancellationToken).ConfigureAwait(false);
        string? lastStage = null;
        while (true)
        {
            if (status.Stage is { } stage && stage != lastStage)
            {
                lastStage = stage;
                await imports.SetStageAsync(sourceId, stage, cancellationToken).ConfigureAwait(false);
            }
            progress?.Report(new ImportProgress(status.Stage ?? status.Status, status.Progress?.Done ?? 0, status.Progress?.Total));
            if (status.IsTerminal)
            {
                break;
            }
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            status = await engine.GetJobAsync(request.JobId, cancellationToken).ConfigureAwait(false);
        }
        if (status.Status != "succeeded")
        {
            throw new EngineProblemException(status.Error ?? new EngineProblem("urn:cybernalar:ipc:internal", "Job failed without details", 500, "internal", null, null, false));
        }
        var result = status.Result ?? await ReadResultRefAsync(status.ResultRef, cancellationToken).ConfigureAwait(false);
        if (!result.Source.Sha256Verified)
        {
            throw new EngineProblemException(new EngineProblem("urn:cybernalar:ipc:hash_mismatch", "The engine did not verify the file hash", 409, "hash_mismatch", null, null, false));
        }
        return result;
    }

    /// <summary>Hasil &gt; 8 MiB ditulis engine ke workspace/tmp/jobs; hash diverifikasi sebelum dibaca.</summary>
    private async Task<ImportParseResult> ReadResultRefAsync(EngineResultRef? reference, CancellationToken cancellationToken)
    {
        var workspace = workspaces.Current ?? throw new InvalidOperationException("The workspace was closed while an import was running.");
        if (reference is null)
        {
            throw new InvalidDataException("The engine did not send a result.");
        }
        var root = Path.GetFullPath(workspace.RootPath) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(workspace.RootPath, reference.Path));
        if (!full.StartsWith(root, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The engine result is outside the workspace.");
        }
        var bytes = await File.ReadAllBytesAsync(full, cancellationToken).ConfigureAwait(false);
        File.Delete(full);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != reference.Sha256)
        {
            throw new InvalidDataException("The engine result hash does not match.");
        }
        return JsonSerializer.Deserialize(bytes, EngineImportJsonContext.Default.ImportParseResult)
            ?? throw new InvalidDataException("The engine result is empty.");
    }

    private async Task CancelQuietlyAsync(string jobId)
    {
        try
        {
            await engine.CancelJobAsync(jobId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or EngineProblemException or InvalidOperationException)
        {
            // Engine mungkin sudah berhenti; status sumber tetap dicatat dibatalkan.
        }
    }

    private static IReadOnlyList<string> PathBases(ImportCommand command, Asset asset)
    {
        var bases = new List<string>();
        void Add(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
            {
                return;
            }
            var normalized = value.Replace('\\', '/').TrimEnd('/') + "/";
            if (!bases.Contains(normalized, StringComparer.Ordinal))
            {
                bases.Add(normalized);
            }
        }
        Add(command.PathBase);
        if (asset.Type is AssetType.SourceRepository or AssetType.DependencyManifest or AssetType.Configuration or AssetType.DesktopArtifact)
        {
            Add(asset.Type == AssetType.DependencyManifest ? Path.GetDirectoryName(asset.Locator) : asset.Locator);
        }
        return bases;
    }
}

public sealed record ImportReadiness(Assessment Assessment, Asset Asset, int IncludeRuleCount, int ExcludeRuleCount);
