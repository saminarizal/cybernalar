using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Scans;
using CyberNalar.Desktop.ViewModels.Pages;
using CyberNalar.Domain;
using Microsoft.Extensions.Logging;

namespace CyberNalar.Desktop.Services;

public sealed record ScanRunRequest(string ProjectId, string AssessmentId, string AssessmentName, string AssetId, string AssetName,
    IReadOnlyList<string> ScannerIds, bool InstallFirst, bool AnalyzeWithAi);

/// <summary>
/// Menjalankan pemindaian otomatis di luar siklus hidup halaman, seperti <see cref="ImportCoordinator"/>: pengguna boleh
/// berpindah menu dan proses tetap berjalan. Satu pemindaian pada satu waktu. Menutup aplikasi menghentikan proses.
/// </summary>
public sealed partial class ScanCoordinator(ScanService scans, PrioritizationService ranking, AiAnalysisService ai,
    NotificationService notifications, ILogger<ScanCoordinator> logger) : ObservableObject, IDisposable
{
    public const int AiTopFindings = 10;
    private CancellationTokenSource? _cts;

    public ObservableCollection<ScanOutcomeRow> Outcomes { get; } = [];

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _hasRun;
    [ObservableProperty] private string? _assessmentId;
    [ObservableProperty] private string? _projectId;
    [ObservableProperty] private string? _assetId;
    [ObservableProperty] private string _assessmentName = string.Empty;
    [ObservableProperty] private string _assetName = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string? _error;

    public bool HasError => Error is not null;
    public bool HasOutcomes => Outcomes.Count > 0;

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    /// <summary>Dipanggil tanpa ditunggu oleh halaman; semua galat ditangani di sini.</summary>
    public async Task RunAsync(ScanRunRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IsRunning)
        {
            throw new DomainRuleException("Another scan is still running. Wait for it or stop it first.");
        }
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        (ProjectId, AssessmentId, AssetId, AssessmentName, AssetName) = (request.ProjectId, request.AssessmentId, request.AssetId, request.AssessmentName, request.AssetName);
        Outcomes.Clear();
        OnPropertyChanged(nameof(HasOutcomes));
        Error = null;
        IsRunning = true;
        HasRun = true;
        var progress = new Progress<ScanProgress>(p => StatusText = p.Total is > 0 && p.Stage == "downloading"
            ? $"Downloading and verifying tools · {p.Done * 100 / p.Total.Value}%"
            : p.Message);
        try
        {
            if (request.InstallFirst)
            {
                StatusText = "Downloading and verifying tools";
                await scans.InstallAsync(request.ProjectId, request.ScannerIds, progress, token).ConfigureAwait(true);
            }
            var results = await scans.RunAsync(new ScanCommand(request.AssessmentId, request.AssetId, request.ScannerIds), progress, null, token).ConfigureAwait(true);
            foreach (var r in results)
            {
                Outcomes.Add(new ScanOutcomeRow(ScannerCatalog.Get(r.ToolId).Name, r.Status, r.Message));
            }
            OnPropertyChanged(nameof(HasOutcomes));
            if (results.Any(r => r.Import is { NewFindingCount: > 0 } or { MergedFindingCount: > 0 }))
            {
                await AnalyzeAsync(request.ProjectId, request.AnalyzeWithAi, token).ConfigureAwait(true);
            }
            else
            {
                StatusText = "Scan finished. No new findings to rank.";
            }
            var failed = results.Count(r => r.Status == "failed");
            if (failed > 0)
            {
                notifications.Error($"Scan of {AssetName} finished with {Counted.Of(failed, "failed tool")}. Open Import to see why.");
            }
            else
            {
                notifications.Success($"Scan of {AssetName} finished. {StatusText}");
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Scan stopped. Results imported before stopping are kept.";
        }
        catch (Exception ex) when (ex is DomainRuleException or EngineProblemException or AiOperationException or HttpRequestException or InvalidDataException or ImportFailedException or IOException)
        {
            Error = ex is EngineProblemException ep ? ep.Problem.Describe() : ex.Message;
            StatusText = string.Empty;
            notifications.Error($"Scan of {AssetName} failed: {Error}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnexpected(ex);
            Error = "Unexpected error; details are recorded in the application log.";
            StatusText = string.Empty;
            notifications.Error($"Scan of {AssetName} failed unexpectedly.");
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>Menjalankan uji ketahanan di latar belakang (ADR-0026), memakai mesin status dan sidebar yang sama.</summary>
    public async Task RunResilienceAsync(ScanRunRequest request, ResilienceOptions options)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        if (IsRunning)
        {
            throw new DomainRuleException("Another scan is still running. Wait for it or stop it first.");
        }
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        (ProjectId, AssessmentId, AssetId, AssessmentName, AssetName) = (request.ProjectId, request.AssessmentId, request.AssetId, request.AssessmentName, request.AssetName);
        Outcomes.Clear();
        OnPropertyChanged(nameof(HasOutcomes));
        Error = null;
        IsRunning = true;
        HasRun = true;
        var progress = new Progress<ScanProgress>(p => StatusText = p.Message);
        try
        {
            var result = await scans.RunResilienceAsync(request.AssessmentId, request.AssetId, options, progress, null, token).ConfigureAwait(true);
            Outcomes.Add(new ScanOutcomeRow("Resilience test", result.Status, result.Message));
            OnPropertyChanged(nameof(HasOutcomes));
            if (result.Import is { NewFindingCount: > 0 } or { MergedFindingCount: > 0 })
            {
                await AnalyzeAsync(request.ProjectId, request.AnalyzeWithAi, token).ConfigureAwait(true);
            }
            else if (result.Status != "failed")
            {
                StatusText = "Resilience test finished. No new findings to rank.";
            }
            if (result.Status == "failed")
            {
                notifications.Error($"Resilience test of {AssetName} failed. Open Import to see why.");
            }
            else
            {
                notifications.Success($"Resilience test of {AssetName} finished. {StatusText}");
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Resilience test stopped. Findings recorded before stopping are kept.";
        }
        catch (Exception ex) when (ex is DomainRuleException or EngineProblemException or AiOperationException or HttpRequestException or InvalidDataException or ImportFailedException or IOException)
        {
            Error = ex is EngineProblemException ep ? ep.Problem.Describe() : ex.Message;
            StatusText = string.Empty;
            notifications.Error($"Resilience test of {AssetName} failed: {Error}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnexpected(ex);
            Error = "Unexpected error; details are recorded in the application log.";
            StatusText = string.Empty;
            notifications.Error($"Resilience test of {AssetName} failed unexpectedly.");
        }
        finally
        {
            IsRunning = false;
        }
    }

    private async Task AnalyzeAsync(string projectId, bool analyzeWithAi, CancellationToken token)
    {
        StatusText = "Ranking findings with TOPSIS";
        var ranked = await ranking.RankAsync(projectId, cancellationToken: token).ConfigureAwait(true);
        if (!analyzeWithAi)
        {
            StatusText = $"{Counted.Of(ranked.Items.Count, "finding")} ranked with TOPSIS.";
            return;
        }
        var top = ranked.Items.OrderBy(i => i.Rank).Take(AiTopFindings).ToList();
        var done = 0;
        foreach (var item in top)
        {
            token.ThrowIfCancellationRequested();
            StatusText = $"AI analysis of top findings · {done + 1} of {top.Count}";
            try
            {
                await ai.AnalyzeFindingAsync(item.FindingId, cancellationToken: token).ConfigureAwait(true);
                done++;
            }
            catch (Exception ex) when (ex is AiOperationException or EngineProblemException)
            {
                var reason = ex is EngineProblemException ep ? ep.Problem.Describe() : ex.Message;
                StatusText = $"{Counted.Of(ranked.Items.Count, "finding")} ranked with TOPSIS. AI analysis stopped: {reason}";
                return;
            }
        }
        StatusText = $"{Counted.Of(ranked.Items.Count, "finding")} ranked; AI hypotheses for the top {done} await your review.";
    }

    public void Stop()
    {
        if (IsRunning)
        {
            _cts?.Cancel();
            StatusText = "Stopping…";
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The automatic scan failed unexpectedly")]
    private partial void LogUnexpected(Exception ex);
}
