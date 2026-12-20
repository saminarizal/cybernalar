using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Persistence;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Ai;
using CyberNalar.Domain.Ai;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>Sasaran halaman AI: proyek dan (opsional) temuan yang langsung dipilih.</summary>
public sealed record AiTarget(string ProjectId, string? FindingId = null);

/// <summary>
/// 15 · Analis AI. Antrean temuan (urut prioritas kontekstual bila sudah diperingkat), analisis berbasis bukti per
/// temuan dengan riwayat versi, tinjauan analis atas analisis, dan peringkat prioritas yang ditampilkan terpisah dari
/// severity teknis. Tidak ada aksi di halaman ini yang mengubah status validasi temuan.
/// </summary>
public sealed partial class AiAnalystViewModel(
    AiAnalysisService ai,
    PrioritizationService prioritization,
    IProjectRepository projects,
    UiErrorHandler errors,
    INavigationService navigation) : PageViewModel
{
    private CancellationTokenSource? _running;

    public override string Title => "Analis AI";
    public override string NavKey => "ai";

    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public ObservableCollection<AiQueueRowViewModel> Queue { get; } = [];
    public ObservableCollection<AiAnalysisDetailViewModel> Versions { get; } = [];
    public ObservableCollection<PriorityRowViewModel> Ranking { get; } = [];

    public static IReadOnlyList<ChoiceOption<AiReviewVerdict>> Verdicts { get; } =
    [
        new(AiReviewVerdict.Accepted, "Terima analisis"),
        new(AiReviewVerdict.NeedsRevision, "Perlu revisi"),
        new(AiReviewVerdict.Rejected, "Tolak analisis"),
    ];

    public static IReadOnlyList<ChoiceOption<PriorityWeighting>> Weightings { get; } =
    [
        new(PriorityWeighting.Equal, "Bobot sama"),
        new(PriorityWeighting.Entropy, "Bobot entropi (dari data)"),
    ];

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSelection))] [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))] private AiQueueRowViewModel? _selectedRow;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasAnalysis), nameof(NoAnalysis))] [NotifyCanExecuteChangedFor(nameof(SaveReviewCommand))] private AiAnalysisDetailViewModel? _selectedVersion;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand), nameof(RankCommand))] [NotifyPropertyChangedFor(nameof(IsIdle))] private bool _isBusy;
    [ObservableProperty] private string? _progressText;
    [ObservableProperty] private bool _useRetrieval = true;
    [ObservableProperty] private bool _useAiInRanking = true;
    [ObservableProperty] private ChoiceOption<PriorityWeighting> _selectedWeighting = Weightings[0];
    [ObservableProperty] private string? _rankingInfo;
    [ObservableProperty] private string _modelInfo = string.Empty;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SaveReviewCommand))] [NotifyPropertyChangedFor(nameof(ReviewHint))] private ChoiceOption<AiReviewVerdict>? _selectedVerdict;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SaveReviewCommand))] [NotifyPropertyChangedFor(nameof(ReviewHint))] private string _reviewNote = string.Empty;

    public bool HasSelection => SelectedRow is not null;
    public bool HasAnalysis => SelectedVersion is not null;
    public bool NoAnalysis => SelectedRow is not null && SelectedVersion is null;
    public bool IsIdle => !IsBusy;
    public bool IsEmpty => !IsLoading && Queue.Count == 0;
    public bool HasRanking => Ranking.Count > 0;

    public string ReviewHint => SelectedVerdict?.Value is AiReviewVerdict.Accepted or null
        ? "Menerima analisis tidak mengubah status validasi temuan; keputusan validasi dibuat di Tinjauan validasi."
        : $"Alasan wajib minimal {AiAnalysisReview.MinimumNoteLength} karakter ({ReviewNote.Trim().Length} saat ini).";

    protected override async Task OnLoadAsync(object? parameter)
    {
        var target = parameter as AiTarget ?? (parameter is string id ? new AiTarget(id) : null);
        ProjectOptions.Clear();
        foreach (var p in await projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        var settings = await ai.GetSettingsAsync().ConfigureAwait(true);
        ModelInfo = $"{settings.Model} · {(settings.Locality == AiLocality.Local ? "lokal" : "jarak jauh")}";
        _selectedProject = ProjectOptions.FirstOrDefault(o => o.Id == target?.ProjectId) ?? ProjectOptions.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedProject));
        await LoadProjectAsync(target?.FindingId).ConfigureAwait(true);
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value) => _ = LoadProjectAsync(null);

    partial void OnSelectedRowChanged(AiQueueRowViewModel? value) => _ = LoadHistoryAsync();

    partial void OnSelectedVersionChanged(AiAnalysisDetailViewModel? value)
    {
        SelectedVerdict = null;
        ReviewNote = string.Empty;
    }

    private async Task LoadProjectAsync(string? findingId)
    {
        Queue.Clear();
        Ranking.Clear();
        RankingInfo = null;
        if (SelectedProject?.Id is not { } projectId)
        {
            OnPropertyChanged(nameof(IsEmpty));
            return;
        }
        await RefreshQueueAsync(projectId, findingId).ConfigureAwait(true);
        ShowRanking(await prioritization.LatestAsync(projectId).ConfigureAwait(true));
    }

    private async Task RefreshQueueAsync(string projectId, string? keepFindingId)
    {
        var keep = keepFindingId ?? SelectedRow?.FindingId;
        Queue.Clear();
        foreach (var item in await ai.QueueAsync(projectId).ConfigureAwait(true))
        {
            Queue.Add(new AiQueueRowViewModel(item));
        }
        OnPropertyChanged(nameof(IsEmpty));
        SelectedRow = Queue.FirstOrDefault(q => q.FindingId == keep) ?? Queue.FirstOrDefault();
    }

    private async Task LoadHistoryAsync(string? selectId = null)
    {
        Versions.Clear();
        SelectedVersion = null;
        if (SelectedRow is null)
        {
            return;
        }
        foreach (var view in await ai.HistoryAsync(SelectedRow.FindingId).ConfigureAwait(true))
        {
            Versions.Add(new AiAnalysisDetailViewModel(view));
        }
        SelectedVersion = Versions.FirstOrDefault(v => v.Id == selectId) ?? Versions.FirstOrDefault();
    }

    private void ShowRanking(PriorityRankingView? ranking)
    {
        Ranking.Clear();
        if (ranking is null)
        {
            RankingInfo = "Belum ada peringkat prioritas untuk proyek ini.";
            OnPropertyChanged(nameof(HasRanking));
            return;
        }
        foreach (var item in ranking.Items)
        {
            Ranking.Add(new PriorityRowViewModel(item));
        }
        var tau = ranking.Sensitivity?["one_at_a_time"]?["min_kendall_tau"]?.GetValue<double?>();
        var excluded = ranking.Excluded.Count;
        RankingInfo = $"{PrioritizationService.Method(ranking.Method)} {ranking.MethodVersion} · {(ranking.Weighting == PriorityWeighting.Entropy ? "bobot entropi" : "bobot sama")}"
            + $" · {(ranking.UseAiHypothesis ? "memakai hipotesis AI sebagai salah satu masukan keyakinan bukti" : "tanpa hipotesis AI")}"
            + (tau is { } t ? $" · stabilitas (Kendall τ minimum, bobot ±20%) {t.ToString("0.00", CultureInfo.InvariantCulture)}" : string.Empty)
            + (excluded > 0 ? $" · {excluded} temuan dikecualikan karena keputusan analis" : string.Empty)
            + $" · {ranking.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"))}";
        OnPropertyChanged(nameof(HasRanking));
    }

    private bool CanRun() => !IsBusy && SelectedRow is not null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task AnalyzeAsync()
    {
        var row = SelectedRow!;
        await RunAsync(async ct =>
        {
            var view = await ai.AnalyzeFindingAsync(row.FindingId, UseRetrieval, Progress(), ct).ConfigureAwait(true);
            await RefreshQueueAsync(SelectedProject!.Id!, row.FindingId).ConfigureAwait(true);
            await LoadHistoryAsync(view.Id).ConfigureAwait(true);
        }, view => $"Analisis versi baru disimpan untuk {row.Key}. Hasilnya hipotesis, bukan bukti.").ConfigureAwait(true);
    }

    private bool CanRank() => !IsBusy && SelectedProject?.Id is not null;

    [RelayCommand(CanExecute = nameof(CanRank))]
    private async Task RankAsync()
    {
        var projectId = SelectedProject!.Id!;
        await RunAsync(async ct =>
        {
            var ranking = await prioritization.RankAsync(projectId, PriorityMethod.Topsis, SelectedWeighting.Value, UseAiInRanking, true, ct).ConfigureAwait(true);
            ShowRanking(ranking);
            await RefreshQueueAsync(projectId, null).ConfigureAwait(true);
        }, _ => "Peringkat prioritas kontekstual dihitung dan disimpan.").ConfigureAwait(true);
    }

    [RelayCommand]
    private void Cancel() => _running?.Cancel();

    private async Task RunAsync(Func<CancellationToken, Task> action, Func<object?, string> success)
    {
        IsBusy = true;
        ProgressText = "Menyiapkan engine…";
        _running = new CancellationTokenSource();
        try
        {
            await errors.RunAsync(() => action(_running.Token), success(null)).ConfigureAwait(true);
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

    private bool CanSaveReview() => SelectedVersion is { Failed: false } && SelectedVerdict is not null
        && (SelectedVerdict.Value == AiReviewVerdict.Accepted || ReviewNote.Trim().Length >= AiAnalysisReview.MinimumNoteLength);

    [RelayCommand(CanExecute = nameof(CanSaveReview))]
    private async Task SaveReviewAsync()
    {
        var version = SelectedVersion!;
        var items = version.ReviewChoices.Select(c => c.ToReview()).OfType<AiReviewItem>().ToList();
        if (await errors.RunAsync(() => ai.ReviewAsync(version.Id, SelectedVerdict!.Value, ReviewNote, items), "Tinjauan analis atas analisis AI disimpan dan diaudit.").ConfigureAwait(true))
        {
            await LoadHistoryAsync(version.Id).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private Task OpenFinding() => SelectedRow is null ? Task.CompletedTask : navigation.NavigateAsync<FindingDetailViewModel>(SelectedRow.FindingId);

    [RelayCommand]
    private Task OpenDecision() => SelectedProject?.Id is not { } p ? Task.CompletedTask : navigation.NavigateAsync<AiValidationReviewViewModel>(new AiTarget(p, SelectedRow?.FindingId));

    [RelayCommand]
    private Task OpenRanked(PriorityRowViewModel? row)
    {
        if (row is not null)
        {
            SelectedRow = Queue.FirstOrDefault(q => q.FindingId == row.FindingId);
        }
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenSettings() => navigation.NavigateAsync<AiModelSettingsViewModel>(SelectedProject?.Id);
}
