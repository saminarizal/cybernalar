using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Engine;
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
/// Kartu pemindaian otomatis di halaman Impor (ADR-0025): pilih alat dan izin jaringan proyek. Prosesnya dijalankan
/// <see cref="ScanCoordinator"/> sehingga tetap berjalan saat pengguna pindah menu.
/// </summary>
public sealed partial class ScanPanelViewModel : ObservableObject, IDisposable
{
    private readonly ScanService _scans;
    private readonly UiErrorHandler _errors;
    private Assessment? _assessment;
    private Asset? _asset;
    private bool _loadingSettings;

    public ScanPanelViewModel(ScanService scans, ScanCoordinator run, UiErrorHandler errors)
    {
        _scans = scans;
        _errors = errors;
        Run = run;
        Run.PropertyChanged += OnRunChanged;
    }

    /// <summary>Melepas langganan ke koordinator singleton saat halaman ditinggalkan; pemindaian tetap berjalan.</summary>
    public void Dispose() => Run.PropertyChanged -= OnRunChanged;

    private void OnRunChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ScanCoordinator.IsRunning) or nameof(ScanCoordinator.AssetId) or nameof(ScanCoordinator.HasRun))
        {
            if (e.PropertyName == nameof(ScanCoordinator.IsRunning) && !Run.IsRunning)
            {
                _ = RefreshToolsAsync();
            }
            Notify();
        }
    }

    public ScanCoordinator Run { get; }
    public ObservableCollection<ScanToolOptionViewModel> Tools { get; } = [];

    [ObservableProperty] private bool _isAvailable;
    [ObservableProperty] private bool _isWeb;
    [ObservableProperty] private string _targetText = string.Empty;
    [ObservableProperty] private string? _blockedReason;
    [ObservableProperty] private bool _allowToolData;
    [ObservableProperty] private bool _allowTargetNetwork;
    [ObservableProperty] private bool _allowOsvApi;
    [ObservableProperty] private bool _analyzeWithAi = true;
    [ObservableProperty] private bool _allowResilience;
    [ObservableProperty] private int _resilienceMaxRps = 50;
    [ObservableProperty] private int _resilienceDurationS = 120;
    [ObservableProperty] private bool _resilienceConnectionProbe = true;

    public bool HasBlockedReason => BlockedReason is not null;
    public bool IsRunning => Run.IsRunning;

    /// <summary>Status dan hasil ditampilkan bila pemindaian terakhir (atau yang sedang berjalan) untuk aset ini.</summary>
    public bool ShowRun => Run.HasRun && _asset is not null && Run.AssetId == _asset.Id && Run.AssessmentId == _assessment?.Id;

    /// <summary>Pemindaian lain sedang berjalan di latar belakang untuk aset atau asesmen lain.</summary>
    public bool OtherScanRunning => Run.IsRunning && !ShowRun;
    public string OtherScanText => $"A scan of {Run.AssetName} ({Run.AssessmentName}) is running in the background. Start a new scan when it finishes.";
    public bool CanRun => IsAvailable && BlockedReason is null && !Run.IsRunning && Tools.Any(t => t.IsSelected);
    public bool IsCode => IsAvailable && !IsWeb;

    /// <summary>Uji ketahanan hanya untuk aset web yang tidak terhalang gerbang (ADR-0026).</summary>
    public bool ShowResilience => IsAvailable && IsWeb && BlockedReason is null;
    public bool CanRunResilience => ShowResilience && AllowResilience && !Run.IsRunning;

    public async Task LoadAsync(Assessment? assessment, Asset? asset)
    {
        _assessment = assessment;
        _asset = asset;
        Tools.Clear();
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
            var plan = await _scans.PlanAsync(assessment.Id, asset.Id).ConfigureAwait(true);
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
        var settings = await _scans.GetSettingsAsync(assessment.ProjectId).ConfigureAwait(true);
        AllowToolData = settings.AllowToolData;
        AllowTargetNetwork = settings.AllowTargetNetwork;
        AllowOsvApi = settings.AllowOsvApi;
        AllowResilience = settings.AllowResilience;
        _loadingSettings = false;
        await RefreshToolsAsync().ConfigureAwait(true);
        Notify();
    }

    private async Task RefreshToolsAsync()
    {
        if (Tools.Count == 0)
        {
            return;
        }
        try
        {
            var managed = await _scans.ToolStatusAsync().ConfigureAwait(true);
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
    partial void OnAllowResilienceChanged(bool value) { _ = SaveSettingsAsync(); Notify(); }
    partial void OnBlockedReasonChanged(string? value) => Notify();

    private async Task SaveSettingsAsync()
    {
        if (_loadingSettings || _assessment is null)
        {
            return;
        }
        await _errors.RunAsync(() => _scans.SaveSettingsAsync(new ProjectScanSettings(_assessment.ProjectId, AllowTargetNetwork, AllowToolData, AllowOsvApi, AllowResilience))).ConfigureAwait(true);
    }

    [RelayCommand]
    private void Start()
    {
        if (_assessment is null || _asset is null || !CanRun)
        {
            return;
        }
        var selected = Tools.Where(t => t.IsSelected).ToList();
        var request = new ScanRunRequest(_assessment.ProjectId, _assessment.Id, _assessment.Name, _asset.Id, _asset.Name,
            selected.Select(t => t.Scanner.Id).ToList(), selected.Any(t => t.StatusTone != "success"), AnalyzeWithAi);
        _ = _errors.RunAsync(() => Run.RunAsync(request));
        Notify();
    }

    [RelayCommand]
    private void StartResilience()
    {
        if (_assessment is null || _asset is null || !CanRunResilience)
        {
            return;
        }
        var request = new ScanRunRequest(_assessment.ProjectId, _assessment.Id, _assessment.Name, _asset.Id, _asset.Name, [], false, AnalyzeWithAi);
        var options = new ResilienceOptions(MaxRps: ResilienceMaxRps, DurationSeconds: ResilienceDurationS, ConnectionProbe: ResilienceConnectionProbe);
        _ = _errors.RunAsync(() => Run.RunResilienceAsync(request, options));
        Notify();
    }

    [RelayCommand]
    private void Stop() => Run.Stop();

    private void Notify()
    {
        OnPropertyChanged(nameof(HasBlockedReason));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(ShowRun));
        OnPropertyChanged(nameof(OtherScanRunning));
        OnPropertyChanged(nameof(OtherScanText));
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(IsCode));
        OnPropertyChanged(nameof(ShowResilience));
        OnPropertyChanged(nameof(CanRunResilience));
        StartCommand.NotifyCanExecuteChanged();
        StartResilienceCommand.NotifyCanExecuteChanged();
    }
}
