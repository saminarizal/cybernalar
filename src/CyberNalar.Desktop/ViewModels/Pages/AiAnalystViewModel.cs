using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Persistence;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Ai;
using CyberNalar.Domain;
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

    public override string Title => "AI Analyst";
    public override string NavKey => "ai";

    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public ObservableCollection<AiQueueRowViewModel> Queue { get; } = [];
    public ObservableCollection<AiAnalysisDetailViewModel> Versions { get; } = [];
    public ObservableCollection<PriorityRowViewModel> Ranking { get; } = [];

    public static IReadOnlyList<ChoiceOption<AiReviewVerdict>> Verdicts { get; } =
    [
        new(AiReviewVerdict.Accepted, "Accept analysis"),
        new(AiReviewVerdict.NeedsRevision, "Needs revision"),
        new(AiReviewVerdict.Rejected, "Reject analysis"),
    ];

    public static IReadOnlyList<ChoiceOption<PriorityWeighting>> Weightings { get; } =
    [
        new(PriorityWeighting.Equal, "Equal weights"),
        new(PriorityWeighting.Entropy, "Entropy weights (from data)"),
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
        ? "Accepting an analysis does not change the finding's validation status; validation decisions are made in Validation review."
        : $"A reason of at least {AiAnalysisReview.MinimumNoteLength} characters is required ({ReviewNote.Trim().Length} now).";

    protected override async Task OnLoadAsync(object? parameter)
    {
        var target = parameter as AiTarget ?? (parameter is string id ? new AiTarget(id) : null);
        ProjectOptions.Clear();
        foreach (var p in await projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        var settings = await ai.GetSettingsAsync().ConfigureAwait(true);
        ModelInfo = $"{settings.Model} · {(settings.Locality == AiLocality.Local ? "local" : "remote")}";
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
            RankingInfo = "No priority ranking for this project yet.";
            OnPropertyChanged(nameof(HasRanking));
            return;
        }
        foreach (var item in ranking.Items)
        {
            Ranking.Add(new PriorityRowViewModel(item));
        }
        var tau = ranking.Sensitivity?["one_at_a_time"]?["min_kendall_tau"]?.GetValue<double?>();
        var excluded = ranking.Excluded.Count;
        RankingInfo = $"{PrioritizationService.Method(ranking.Method)} {ranking.MethodVersion} · {(ranking.Weighting == PriorityWeighting.Entropy ? "entropy weights" : "equal weights")}"
            + $" · {(ranking.UseAiHypothesis ? "uses the AI hypothesis as one input to evidence confidence" : "without the AI hypothesis")}"
            + (tau is { } t ? $" · stability (minimum Kendall τ, weights ±20%) {t.ToString("0.00", CultureInfo.InvariantCulture)}" : string.Empty)
            + (excluded > 0 ? $" · {Counted.Of(excluded, "finding")} excluded by analyst decision" : string.Empty)
            + $" · {ranking.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"))}";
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
        }, view => $"A new analysis version was saved for {row.Key}. The result is a hypothesis, not evidence.").ConfigureAwait(true);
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
        }, _ => "Contextual priority ranking calculated and saved.").ConfigureAwait(true);
    }

    [RelayCommand]
    private void Cancel() => _running?.Cancel();

    private async Task RunAsync(Func<CancellationToken, Task> action, Func<object?, string> success)
    {
        IsBusy = true;
        ProgressText = "Preparing the engine…";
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
        if (await errors.RunAsync(() => ai.ReviewAsync(version.Id, SelectedVerdict!.Value, ReviewNote, items), "Analyst reviews of AI analyses are stored and audited.").ConfigureAwait(true))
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
