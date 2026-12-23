using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Ai;
using CyberNalar.Desktop.ViewModels.Findings;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>
/// 16 · Tinjauan validasi. Analis memutuskan status temuan yang belum diputuskan sambil melihat hipotesis AI terakhir.
/// Keputusan selalu milik analis (wajib beralasan, append-only, diaudit); id analisis AI yang terlihat dicatat pada
/// keputusan agar pengaruh AI dapat ditelusuri (ADR-0021). AI tidak pernah memilih atau mengisi status.
/// </summary>
public sealed partial class AiValidationReviewViewModel(
    AiAnalysisService ai,
    ValidationService validation,
    IEvidenceRepository evidenceRepository,
    IProjectRepository projects,
    UiErrorHandler errors,
    INavigationService navigation) : PageViewModel
{
    public override string Title => "Validation review";
    public override string NavKey => "ai";

    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public ObservableCollection<AiQueueRowViewModel> Pending { get; } = [];
    public ObservableCollection<EvidenceChoiceViewModel> EvidenceChoices { get; } = [];
    public IReadOnlyList<StatusChoice> StatusChoices { get; } = ValidationPolicy.Selectable.Select(s => new StatusChoice(s)).ToList();

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSelection), nameof(DecisionTitle))] private AiQueueRowViewModel? _selected;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSeenAnalysis), nameof(NoSeenAnalysis))] private AiAnalysisDetailViewModel? _seen;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NeedsDetailPage), nameof(NeedsEvidence), nameof(Hint))] [NotifyCanExecuteChangedFor(nameof(SaveCommand))] private StatusChoice? _selectedStatus;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Hint))] [NotifyCanExecuteChangedFor(nameof(SaveCommand))] private string _reason = string.Empty;

    public bool HasSelection => Selected is not null;
    public bool HasSeenAnalysis => Seen is not null;
    public bool NoSeenAnalysis => Selected is not null && Seen is null;
    public bool IsEmpty => !IsLoading && Pending.Count == 0;
    public string PendingTitle => $"Undecided · {Pending.Count}";
    public string DecisionTitle => Selected is null ? "Decision" : $"Decision for {Selected.Key}";

    /// <summary>Duplikat dan risiko diterima memerlukan rincian tambahan yang hanya tersedia di detail temuan.</summary>
    public bool NeedsDetailPage => SelectedStatus?.Status is ValidationStatus.Duplicate or ValidationStatus.RiskAccepted;
    public bool NeedsEvidence => SelectedStatus is { } s && ValidationPolicy.RequiresEvidence(s.Status);

    public string Hint => SelectedStatus is null ? "Choose a status. AI does not choose a status for you."
        : NeedsDetailPage ? "This status needs a primary finding, or an owner and a review date. Continue in the finding details."
        : $"A reason of at least {ValidationPolicy.MinimumJustificationLength(SelectedStatus.Status)} characters is required ({Reason.Trim().Length} now)"
          + (NeedsEvidence ? "; select at least one piece of evidence." : ".");

    protected override async Task OnLoadAsync(object? parameter)
    {
        var target = parameter as AiTarget ?? (parameter is string id ? new AiTarget(id) : null);
        ProjectOptions.Clear();
        foreach (var p in await projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        _selectedProject = ProjectOptions.FirstOrDefault(o => o.Id == target?.ProjectId) ?? ProjectOptions.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedProject));
        await LoadAsync(target?.FindingId).ConfigureAwait(true);
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value) => _ = LoadAsync(null);

    partial void OnSelectedChanged(AiQueueRowViewModel? value) => _ = LoadSelectionAsync();

    private async Task LoadAsync(string? findingId)
    {
        Pending.Clear();
        if (SelectedProject?.Id is { } projectId)
        {
            foreach (var item in await ai.QueueAsync(projectId).ConfigureAwait(true))
            {
                if (!ValidationPolicy.IsDecided(item.Validation))
                {
                    Pending.Add(new AiQueueRowViewModel(item));
                }
            }
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(PendingTitle));
        Selected = Pending.FirstOrDefault(p => p.FindingId == findingId) ?? Pending.FirstOrDefault();
    }

    private async Task LoadSelectionAsync()
    {
        Seen = null;
        SelectedStatus = null;
        Reason = string.Empty;
        EvidenceChoices.Clear();
        if (Selected is null)
        {
            return;
        }
        var latest = (await ai.HistoryAsync(Selected.FindingId).ConfigureAwait(true)).FirstOrDefault(a => a.Status == "completed");
        Seen = latest is null ? null : new AiAnalysisDetailViewModel(latest);
        foreach (var e in await evidenceRepository.ListAsync(new EvidenceQuery { FindingId = Selected.FindingId }).ConfigureAwait(true))
        {
            EvidenceChoices.Add(new EvidenceChoiceViewModel(new EvidenceItemViewModel(e)));
        }
    }

    private bool CanSave() => Selected is not null && SelectedStatus is not null && !NeedsDetailPage
        && Reason.Trim().Length >= ValidationPolicy.MinimumJustificationLength(SelectedStatus.Status);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        var row = Selected!;
        var status = SelectedStatus!;
        var command = new ValidationCommand(row.FindingId, status.Status, Reason,
            EvidenceChoices.Where(e => e.IsSelected).Select(e => e.Item.Id).ToList(), AiAnalysisSeenId: Seen?.Id);
        if (await errors.RunAsync(() => validation.DecideAsync(command), $"Analyst decision saved for {row.Key}: {status}.").ConfigureAwait(true))
        {
            var index = Pending.IndexOf(row);
            Pending.Remove(row);
            OnPropertyChanged(nameof(PendingTitle));
            OnPropertyChanged(nameof(IsEmpty));
            Selected = Pending.Count == 0 ? null : Pending[Math.Min(index, Pending.Count - 1)];
        }
    }

    [RelayCommand]
    private void Skip()
    {
        if (Selected is null || Pending.Count < 2)
        {
            return;
        }
        Selected = Pending[(Pending.IndexOf(Selected) + 1) % Pending.Count];
    }

    [RelayCommand]
    private Task OpenFinding() => Selected is null ? Task.CompletedTask : navigation.NavigateAsync<FindingDetailViewModel>(Selected.FindingId);

    [RelayCommand]
    private Task OpenAnalyst() => SelectedProject?.Id is not { } p ? Task.CompletedTask : navigation.NavigateAsync<AiAnalystViewModel>(new AiTarget(p, Selected?.FindingId));
}
