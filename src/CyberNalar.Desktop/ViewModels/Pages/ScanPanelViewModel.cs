using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Scans;
using CyberNalar.Desktop.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed partial class ScanToolOptionViewModel(ScannerInfo scanner) : ObservableObject
{
    public ScannerInfo Scanner { get; } = scanner;
    public string Name => Scanner.Name;
    public string Purpose => Scanner.Purpose;

    [ObservableProperty] private bool _isSelected = true;
    [ObservableProperty] private string _statusText = "Checking…";
    [ObservableProperty] private string _statusTone = "neutral";

    public void Apply(IReadOnlyList<ManagedToolInfo> managed)
    {
        var tool = managed.FirstOrDefault(t => t.Id == Scanner.Id);
        if (tool is null || !tool.Available)
        {
            StatusText = "No official build for this computer";
            StatusTone = "warning";
            IsSelected = false;
            return;
        }
        StatusText = tool.Installed ? $"Ready · {tool.Version}" : $"Download {Bytes(tool.DownloadBytes)} · {tool.Version}";
        StatusTone = tool.Installed ? "success" : "neutral";
    }

    private static string Bytes(long? size) => size is null ? "?" : $"{size.Value / (1024d * 1024d):0} MB";
}

public sealed record ScanOutcomeRow(string Tool, string Status, string Message)
{
    public string Tone => Status switch
    {
        "succeeded" => "success",
        "unchanged" or "skipped" => "neutral",
        _ => "error",
    };

    public string StatusText => Status switch
    {
        "succeeded" => "Imported",
        "unchanged" => "No change",
        "skipped" => "Skipped",
        "cancelled" => "Stopped",
        _ => "Failed",
    };
}

/// <summary>
/// Pemindaian otomatis di halaman Impor (ADR-0025): pilih alat, izin jaringan proyek, jalankan, impor otomatis,
/// lalu peringkat TOPSIS dan (opsional) analisis AI untuk temuan teratas. Hasil AI tetap hipotesis yang ditinjau manusia.
/// </summary>
public sealed partial class ScanPanelViewModel(ScanService scans, PrioritizationService ranking, AiAnalysisService ai, UiErrorHandler errors) : ObservableObject
{
    public const int AiTopFindings = 10;
    private CancellationTokenSource? _cts;
    private Assessment? _assessment;
    private Asset? _asset;
    private bool _loadingSettings;

    public ObservableCollection<ScanToolOptionViewModel> Tools { get; } = [];
    public ObservableCollection<ScanOutcomeRow> Outcomes { get; } = [];

    [ObservableProperty] private bool _isAvailable;
    [ObservableProperty] private bool _isWeb;
    [ObservableProperty] private string _targetText = string.Empty;
    [ObservableProperty] private string? _blockedReason;
    [ObservableProperty] private bool _allowToolData;
    [ObservableProperty] private bool _allowTargetNetwork;
    [ObservableProperty] private bool _allowOsvApi;
    [ObservableProperty] private bool _analyzeWithAi = true;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string? _error;

    public bool HasBlockedReason => BlockedReason is not null;
    public bool HasError => Error is not null;
    public bool HasOutcomes => Outcomes.Count > 0;
    public bool CanRun => IsAvailable && BlockedReason is null && !IsRunning && Tools.Any(t => t.IsSelected);
    public bool IsCode => IsAvailable && !IsWeb;

    public async Task LoadAsync(Assessment? assessment, Asset? asset)
    {
        _assessment = assessment;
        _asset = asset;
        Tools.Clear();
        Error = null;
        BlockedReason = null;
        IsAvailable = false;
        if (assessment is null || asset is null || ScannerCatalog.KindFor(asset.Type) is not { } kind)
        {
            Notify();
            return;
        }
        IsAvailable = true;
        IsWeb = kind == ScanKind.Web;
        foreach (var scanner in ScannerCatalog.For(asset.Type, assessment.Domain))
        {
            var option = new ScanToolOptionViewModel(scanner);
            option.PropertyChanged += (_, _) => Notify();
            Tools.Add(option);
        }
        try
        {
            var plan = await scans.PlanAsync(assessment.Id, asset.Id).ConfigureAwait(true);
            TargetText = IsWeb
                ? $"Target {plan.Target} · only {string.Join(", ", plan.AllowedHosts)} may be contacted"
                : $"Folder {plan.Target}";
        }
        catch (DomainRuleException ex)
        {
            BlockedReason = ex.Message;
            TargetText = asset.Locator;
        }
        _loadingSettings = true;
        var settings = await scans.GetSettingsAsync(assessment.ProjectId).ConfigureAwait(true);
        AllowToolData = settings.AllowToolData;
        AllowTargetNetwork = settings.AllowTargetNetwork;
        AllowOsvApi = settings.AllowOsvApi;
        _loadingSettings = false;
        await RefreshToolsAsync().ConfigureAwait(true);
        Notify();
    }

    private async Task RefreshToolsAsync()
    {
        try
        {
            var managed = await scans.ToolStatusAsync().ConfigureAwait(true);
            foreach (var tool in Tools)
            {
                tool.Apply(managed);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or EngineProblemException or InvalidOperationException or AiOperationException or DomainRuleException)
        {
            foreach (var tool in Tools)
            {
                tool.StatusText = "Engine not reachable";
                tool.StatusTone = "warning";
            }
        }
    }

    partial void OnAllowToolDataChanged(bool value) => _ = SaveSettingsAsync();
    partial void OnAllowTargetNetworkChanged(bool value) => _ = SaveSettingsAsync();
    partial void OnAllowOsvApiChanged(bool value) => _ = SaveSettingsAsync();
    partial void OnBlockedReasonChanged(string? value) => Notify();
    partial void OnErrorChanged(string? value) => Notify();
    partial void OnIsRunningChanged(bool value) => Notify();

    private async Task SaveSettingsAsync()
    {
        if (_loadingSettings || _assessment is null)
        {
            return;
        }
        await errors.RunAsync(() => scans.SaveSettingsAsync(new ProjectScanSettings(_assessment.ProjectId, AllowTargetNetwork, AllowToolData, AllowOsvApi))).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        if (_assessment is null || _asset is null || !CanRun)
        {
            return;
        }
        Outcomes.Clear();
        Error = null;
        IsRunning = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var selected = Tools.Where(t => t.IsSelected).Select(t => t.Scanner.Id).ToList();
        var progress = new Progress<ScanProgress>(p => StatusText = p.Total is > 0 && p.Stage == "downloading"
            ? $"Downloading and verifying tools · {p.Done * 100 / p.Total.Value}%"
            : p.Message);
        try
        {
            if (Tools.Any(t => t.IsSelected && t.StatusTone != "success"))
            {
                StatusText = "Downloading and verifying tools";
                await scans.InstallAsync(_assessment.ProjectId, selected, progress, token).ConfigureAwait(true);
                await RefreshToolsAsync().ConfigureAwait(true);
            }
            var results = await scans.RunAsync(new ScanCommand(_assessment.Id, _asset.Id, selected), progress, null, token).ConfigureAwait(true);
            foreach (var r in results)
            {
                Outcomes.Add(new ScanOutcomeRow(ScannerCatalog.Get(r.ToolId).Name, r.Status, r.Message));
            }
            if (results.Any(r => r.Import is { NewFindingCount: > 0 } or { MergedFindingCount: > 0 }))
            {
                await AnalyzeAsync(token).ConfigureAwait(true);
            }
            else
            {
                StatusText = "Scan finished. No new findings to rank.";
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Scan stopped. Results imported before stopping are kept.";
        }
        catch (Exception ex) when (ex is DomainRuleException or EngineProblemException or AiOperationException or HttpRequestException or InvalidDataException or ImportFailedException)
        {
            Error = ex is EngineProblemException ep ? ep.Problem.Describe() : ex.Message;
            StatusText = string.Empty;
        }
        finally
        {
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
            Notify();
        }
    }

    private async Task AnalyzeAsync(CancellationToken token)
    {
        StatusText = "Ranking findings with TOPSIS";
        var ranked = await ranking.RankAsync(_assessment!.ProjectId, cancellationToken: token).ConfigureAwait(true);
        if (!AnalyzeWithAi)
        {
            StatusText = $"Scan finished. {Counted.Of(ranked.Items.Count, "finding")} ranked with TOPSIS.";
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
            catch (AiOperationException ex)
            {
                StatusText = $"Ranked {Counted.Of(ranked.Items.Count, "finding")} with TOPSIS. AI analysis stopped: {ex.Message}";
                return;
            }
        }
        StatusText = $"Scan finished. {Counted.Of(ranked.Items.Count, "finding")} ranked; AI hypotheses for the top {done} await your review.";
    }

    [RelayCommand]
    private void Stop() => _cts?.Cancel();

    private void Notify()
    {
        OnPropertyChanged(nameof(HasBlockedReason));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(HasOutcomes));
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(IsCode));
        RunCommand.NotifyCanExecuteChanged();
    }
}
