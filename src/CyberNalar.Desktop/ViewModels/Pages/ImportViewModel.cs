using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Scans;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Imports;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Imports;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record AssetChoice(Asset Asset)
{
    public override string ToString() => $"{Asset.Name} ({AssessmentCapabilityCatalog.Label(Asset.Type)})";
}

public sealed record FormatChoice(string Id, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<FormatChoice> All { get; } =
        [new(ImportFormats.Auto, "Auto-detect"), .. ImportFormats.All.Select(f => new FormatChoice(f.Id, f.Label))];

    /// <summary>Teks bantuan daftar format, dari katalog yang sama dengan pilihan di atas.</summary>
    public static string Summary => ImportFormats.Summary + " · max. 200 MB per file";
}

/// <summary>
/// Baris tabel alat. <c>Installed</c> dari engine berarti alat ada di PATH; <paramref name="Managed"/> adalah salinan
/// yang diunduh CyberNalar untuk pemindaian otomatis (ADR-0025), di folder data aplikasi, bukan di PATH.
/// </summary>
public sealed record ToolRowViewModel(ToolInfo Tool, ManagedToolInfo? Managed = null)
{
    /// <summary>Id katalog impor ke id manifest alat terkelola. Semgrep CE / Opengrep dijalankan sebagai Opengrep.</summary>
    public static string ManagedId(string catalogId) => catalogId == "semgrep" ? "opengrep" : catalogId;

    public string Name => Tool.Name;
    public string Formats => string.Join(" · ", Tool.ImportFormats.Select(ImportFileViewModel.FormatLabel));
    public string License => Tool.License;
    public string Hint => Tool.ExportHint ?? string.Empty;
    public bool IsManagedReady => Managed is { Installed: true };
    public bool IsManagedPending => Managed is { Available: true, Installed: false };

    public string StatusText =>
        Tool.Installed ? (Tool.Version is { } v ? $"Installed · {v}" : "Installed")
        : IsManagedReady ? $"Ready in CyberNalar · {Managed!.Version}"
        : IsManagedPending ? $"Auto-download · {Managed!.Version}"
        : "Not installed";

    public string StatusTone => Tool.Installed || IsManagedReady ? "success" : IsManagedPending ? "info" : "neutral";

    public string StatusTip =>
        Tool.Installed ? $"Found on this computer's PATH{(Tool.Executable is { } e ? $": {e}" : string.Empty)}."
        : IsManagedReady ? "Downloaded and SHA-256 verified by CyberNalar for automatic scans. Not on PATH."
        : IsManagedPending ? "Downloaded and verified automatically the first time you run an automatic scan with it."
        : "Install it yourself to run it and import its report.";

    public string? Note => Tool.Note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Tool.Note);
}

/// <summary>
/// 10 · Impor hasil alat dan 11 · Memproses impor. Laporan dipilih, diperiksa terhadap otorisasi dan cakupan
/// asesmen, lalu diproses engine lokal. Pemindaian otomatis (ADR-0025) ada di <see cref="ScanPanelViewModel"/>.
/// </summary>
public sealed partial class ImportViewModel(
    IAssessmentRepository assessments,
    IAssetRepository assets,
    ImportService imports,
    ImportCoordinator coordinator,
    IEngineClient engine,
    IEngineHost engineHost,
    FilePickerService picker,
    UiErrorHandler errors,
    INavigationService navigation,
    ScanPanelViewModel scan) : PageViewModel, IDisposable
{
    public override string Title => "Import";

    /// <summary>Impor berkas dan pemindaian berjalan di koordinator singleton; meninggalkan halaman tidak menghentikannya.</summary>
    public void Dispose() => scan.Dispose();
    public override string NavKey => "assessments";

    public ImportCoordinator Run => coordinator;
    public ScanPanelViewModel Scan => scan;
    public ObservableCollection<ImportFileViewModel> Files { get; } = [];
    public ObservableCollection<AssetChoice> AssetChoices { get; } = [];
    public ObservableCollection<ToolRowViewModel> Tools { get; } = [];
    public IReadOnlyList<FormatChoice> Formats => FormatChoice.All;

    public string FormatSummary => FormatChoice.Summary;

    [ObservableProperty] private Assessment? _assessment;
    [ObservableProperty] private string _assessmentLabel = string.Empty;
    [ObservableProperty] private AssetChoice? _selectedAsset;
    [ObservableProperty] private FormatChoice _selectedFormat = FormatChoice.All[0];
    [ObservableProperty] private string _pathBase = string.Empty;
    [ObservableProperty] private string? _readinessError;
    [ObservableProperty] private string _readinessText = string.Empty;
    [ObservableProperty] private string _toolsText = "Tool availability has not been checked yet.";
    [ObservableProperty] private bool _showProgress;

    public bool IsReady => ReadinessError is null && SelectedAsset is not null;
    public bool CanImport => IsReady && Files.Count > 0 && !coordinator.IsRunning;
    public string ImportButtonText => Files.Count == 1 ? "Import 1 file" : $"Import {Counted.Of(Files.Count, "file")}";
    public string FilesSummary => Files.Count == 0 ? "No files yet" : $"{Counted.Of(Files.Count, "file")} selected";
    public bool HasFiles => Files.Count > 0;
    public bool HasReadinessError => ReadinessError is not null;

    protected override async Task OnLoadAsync(object? parameter)
    {
        Files.Clear();
        AssetChoices.Clear();
        var id = parameter as string ?? coordinator.AssessmentId;
        ShowProgress = coordinator.HasRun && id == coordinator.AssessmentId && (coordinator.IsRunning || parameter is null);
        Assessment = id is null ? null : await assessments.GetAsync(id).ConfigureAwait(true);
        if (Assessment is null)
        {
            ReadinessError = "Choose an assessment from Assessment history to import tool results.";
            Notify();
            return;
        }
        AssessmentLabel = $"{Assessment.Name} · {Labels.ForDomain(Assessment.Domain)}";
        foreach (var asset in await assets.ListByProjectAsync(Assessment.ProjectId).ConfigureAwait(true))
        {
            if (Assessment.Domain == AssessmentDomain.Mixed || AssessmentCapabilityCatalog.For(asset.Type).Any(c => (int)c.Type == (int)Assessment.Domain))
            {
                AssetChoices.Add(new AssetChoice(asset));
            }
        }
        SelectedAsset = AssetChoices.FirstOrDefault();
        if (SelectedAsset is null)
        {
            ReadinessError = $"This project has no assets that fit {Labels.ForDomain(Assessment.Domain)} yet.";
        }
        await RefreshToolsAsync(probe: false).ConfigureAwait(true);
        Notify();
    }

    partial void OnSelectedAssetChanged(AssetChoice? value)
    {
        _ = CheckReadinessAsync();
        _ = scan.LoadAsync(Assessment, value?.Asset);
    }

    private async Task CheckReadinessAsync()
    {
        if (Assessment is null || SelectedAsset is null)
        {
            return;
        }
        try
        {
            var readiness = await imports.CheckReadinessAsync(Assessment.Id, SelectedAsset.Asset.Id).ConfigureAwait(true);
            ReadinessError = null;
            ReadinessText = $"Active authorization · {readiness.IncludeRuleCount} include rules, {Counted.Of(readiness.ExcludeRuleCount, "exclusion")} apply to this asset. Out-of-scope results are quarantined.";
            PathBase = SelectedAsset.Asset.Locator is { } loc && Path.IsPathFullyQualified(loc) ? loc : string.Empty;
        }
        catch (DomainRuleException ex)
        {
            ReadinessError = ex.Message;
            ReadinessText = string.Empty;
        }
        Notify();
    }

    private async Task RefreshToolsAsync(bool probe)
    {
        Tools.Clear();
        if (engineHost.State != EngineState.Running)
        {
            ToolsText = engineHost.State == EngineState.NotConfigured
                ? "The local engine is not configured; the tool list and imports require the engine."
                : "The local engine is not running yet; it starts when an import begins.";
            return;
        }
        try
        {
            var inventory = await engine.GetToolsAsync(probe).ConfigureAwait(true);
            var managed = inventory.Managed.ToDictionary(m => m.Id, StringComparer.Ordinal);
            foreach (var tool in inventory.Tools)
            {
                Tools.Add(new ToolRowViewModel(tool, managed.GetValueOrDefault(ToolRowViewModel.ManagedId(tool.Id))));
            }
            ToolsText = $"Checked on {inventory.Platform}. Tools on PATH are detected by file and --version only. Tools marked CyberNalar are downloaded and verified by the app for automatic scans.";
        }
        catch (Exception ex) when (ex is HttpRequestException or EngineProblemException or InvalidOperationException)
        {
            ToolsText = "The engine cannot be reached to check tools.";
        }
    }

    [RelayCommand]
    private Task ProbeToolsAsync() => RefreshToolsAsync(probe: true);

    [RelayCommand]
    private async Task PickFilesAsync()
    {
        var paths = await picker.PickFilesAsync("Choose tool reports", [FilePickerService.Reports, FilePickerService.Any]).ConfigureAwait(true);
        await errors.RunAsync(async () =>
        {
            foreach (var path in paths.Where(p => Files.All(f => f.Path != Path.GetFullPath(p))))
            {
                var file = await ImportFileViewModel.FromFileAsync(path).ConfigureAwait(true);
                if (Files.Any(f => f.Sha256 == file.Sha256))
                {
                    throw new DomainRuleException($"{file.Name} has the same content as a file already selected.");
                }
                Files.Add(file);
            }
        }).ConfigureAwait(true);
        Notify();
    }

    [RelayCommand]
    private void RemoveFile(ImportFileViewModel? file)
    {
        if (file is not null)
        {
            Files.Remove(file);
            Notify();
        }
    }

    [RelayCommand]
    private async Task PickPathBaseAsync()
    {
        if (await picker.PickFolderAsync("Project root when the tool ran").ConfigureAwait(true) is { } folder)
        {
            PathBase = folder;
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        if (Assessment is null || SelectedAsset is null || Files.Count == 0)
        {
            return;
        }
        var files = Files.ToList();
        Files.Clear();
        ShowProgress = true;
        Notify();
        await errors.RunAsync(() => coordinator.RunAsync(Assessment.Id, Assessment.ProjectId, Assessment.Name, SelectedAsset.Asset.Id, files,
            SelectedFormat.Id, string.IsNullOrWhiteSpace(PathBase) ? null : PathBase.Trim())).ConfigureAwait(true);
        Notify();
    }

    [RelayCommand]
    private void Cancel() => coordinator.Cancel();

    [RelayCommand]
    private void NewImport()
    {
        ShowProgress = false;
        Notify();
    }

    [RelayCommand]
    private Task OpenFindingsAsync() => navigation.NavigateAsync<FindingsViewModel>(new FindingsArgs(coordinator.ProjectId ?? Assessment?.ProjectId, coordinator.AssessmentId ?? Assessment?.Id));

    [RelayCommand]
    private Task BackAsync() => navigation.GoBackAsync();

    private void Notify()
    {
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(CanImport));
        OnPropertyChanged(nameof(ImportButtonText));
        OnPropertyChanged(nameof(FilesSummary));
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(HasReadinessError));
        ImportCommand.NotifyCanExecuteChanged();
    }
}
