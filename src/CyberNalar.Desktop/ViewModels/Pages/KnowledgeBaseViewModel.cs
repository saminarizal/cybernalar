using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Persistence;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Ai;
using CyberNalar.Domain;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>
/// 17 · Basis pengetahuan. Sumber berlisensi jelas dengan versi aktif, umur, dan jumlah potongan; pembaruan dari situs
/// resmi (ditolak dalam mode luring), impor berkas lokal, dokumen pengguna (judul dan lisensi wajib), dan pencarian
/// yang menampilkan sumber@versi serta lisensi setiap hasil.
/// </summary>
public sealed partial class KnowledgeBaseViewModel(KnowledgeBaseService kb, IWorkspaceManager workspaces, FilePickerService picker, UiErrorHandler errors) : PageViewModel
{
    private CancellationTokenSource? _running;

    public override string Title => "Knowledge Base";
    public override string NavKey => "knowledge";

    public ObservableCollection<KbSourceCardViewModel> Sources { get; } = [];
    public ObservableCollection<KbHitViewModel> Hits { get; } = [];

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SearchCommand))] private string _query = string.Empty;
    [ObservableProperty] private string? _indexInfo;
    [ObservableProperty] private string? _searchInfo;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIdle))] [NotifyCanExecuteChangedFor(nameof(UpdateSourceCommand), nameof(ImportSourceCommand), nameof(AddDocumentCommand), nameof(RebuildCommand))] private bool _isBusy;
    [ObservableProperty] private string? _progressText;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(AddDocumentCommand))] private string _documentTitle = string.Empty;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(AddDocumentCommand))] private string _documentLicense = string.Empty;

    public bool IsIdle => !IsBusy;
    public bool Offline => workspaces.Current?.OfflineMode ?? true;
    public string NetworkTone => Offline ? "warning" : "info";
    public string NetworkNote => Offline
        ? "Workspace offline mode is on: official sources can only be loaded from files you downloaded yourself."
        : "Updates download from the publisher's official site; the checksum and version are recorded for every snapshot.";

    protected override async Task OnLoadAsync(object? parameter) => await RefreshAsync().ConfigureAwait(true);

    private async Task RefreshAsync()
    {
        KbCatalogView catalog;
        try
        {
            catalog = await kb.CatalogAsync().ConfigureAwait(true);
        }
        catch (AiOperationException ex)
        {
            Sources.Clear();
            IndexInfo = $"The knowledge base cannot be read: {ex.Message}";
            return;
        }
        Sources.Clear();
        foreach (var s in catalog.Sources)
        {
            Sources.Add(new KbSourceCardViewModel(s, Offline));
        }
        IndexInfo = catalog.IndexedChunks == 0
            ? "The index is empty. Load at least one source so AI analysis can include references."
            : $"Snapshot {catalog.SnapshotId} · {Counted.Of(catalog.IndexedChunks, "chunk")} indexed · mode {string.Join(" + ", catalog.IndexModes)}"
              + (catalog.EmbedModel is { } m ? $" · embedding {m} (local)" : " · no embedding (BM25 only)")
              + (catalog.IndexedAt is { } at ? $" · {at.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"))}" : string.Empty);
        OnPropertyChanged(nameof(Offline));
        OnPropertyChanged(nameof(NetworkNote));
        OnPropertyChanged(nameof(NetworkTone));
    }

    private bool CanSearch() => Query.Trim().Length >= 2;

    [RelayCommand(CanExecute = nameof(CanSearch))]
    private async Task SearchAsync()
    {
        IReadOnlyList<KbHitView> hits = [];
        await errors.RunAsync(async () => hits = await kb.SearchAsync(Query.Trim()).ConfigureAwait(true)).ConfigureAwait(true);
        Hits.Clear();
        foreach (var h in hits)
        {
            Hits.Add(new KbHitViewModel(h));
        }
        SearchInfo = hits.Count == 0 ? "No matching chunks in the active snapshot." : $"{Counted.Of(hits.Count, "result")} from the active snapshot";
    }

    private bool CanRun() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task UpdateSourceAsync(KbSourceCardViewModel? source) => source is null ? Task.CompletedTask
        : RunAsync(ct => kb.UpdateOfficialAsync(source.SourceId, Progress(), ct), $"{source.Title} updated from the official site; the old version is kept as superseded.");

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task ImportSourceAsync(KbSourceCardViewModel? source)
    {
        if (source is null || await picker.PickFileAsync($"Choose the {source.Title} file").ConfigureAwait(true) is not { } path)
        {
            return;
        }
        await RunAsync(ct => kb.ImportFileAsync(source.SourceId, path, null, null, Progress(), ct), $"{source.Title} loaded from a local file.").ConfigureAwait(true);
    }

    private bool CanAddDocument() => !IsBusy && DocumentTitle.Trim().Length >= 3 && DocumentLicense.Trim().Length >= 2;

    [RelayCommand(CanExecute = nameof(CanAddDocument))]
    private async Task AddDocumentAsync()
    {
        if (await picker.PickFileAsync("Choose a document (Markdown, text, or PDF)").ConfigureAwait(true) is not { } path)
        {
            return;
        }
        await RunAsync(ct => kb.ImportFileAsync("user-document", path, DocumentTitle, DocumentLicense, Progress(), ct), $"Document \"{DocumentTitle.Trim()}\" added.").ConfigureAwait(true);
        DocumentTitle = string.Empty;
        DocumentLicense = string.Empty;
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RebuildAsync() => RunAsync(ct => kb.RebuildIndexAsync(Progress(), ct), "The index was rebuilt from the active snapshot.");

    [RelayCommand]
    private void Cancel() => _running?.Cancel();

    private async Task RunAsync(Func<CancellationToken, Task> action, string success)
    {
        IsBusy = true;
        ProgressText = "Preparing the engine…";
        _running = new CancellationTokenSource();
        try
        {
            if (await errors.RunAsync(() => action(_running.Token), success).ConfigureAwait(true))
            {
                await RefreshAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            _running.Dispose();
            _running = null;
            IsBusy = false;
            ProgressText = null;
        }
    }

    private Progress<AiJobProgress> Progress() => new(p => ProgressText = AiText.Stage(p));
}
