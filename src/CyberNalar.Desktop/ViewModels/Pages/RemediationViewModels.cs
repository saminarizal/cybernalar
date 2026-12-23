using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Remediation;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Ai;
using CyberNalar.Domain;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record RemediationCardViewModel(RemediationTaskView Task, DateOnly Today)
{
    public string Id => Task.Id;
    public string Title => Task.Title;
    public string PriorityText => RemediationWorkflow.Label(Task.Priority);
    public string PriorityTone => Task.Priority switch
    {
        RemediationPriority.Critical => "critical",
        RemediationPriority.High => "high",
        RemediationPriority.Medium => "medium",
        _ => "low",
    };

    public string Meta => string.Join(" · ", new[]
    {
        Task.Assignee ?? "Unassigned",
        Task.Status == RemediationStatus.Resolved && Task.ClosedAt is { } c ? $"done {c.ToLocalTime():d MMM}" : Task.DueDate is { } d ? d.ToString("d MMM", CultureInfo.GetCultureInfo("en-US")) : null,
        $"{Counted.Of(Task.Findings.Count, "finding")}",
    }.Where(x => x is not null));

    public bool IsOverdue => RemediationWorkflow.IsOverdue(Task.Status, Task.DueDate, Today);
    public bool ShowProgress => Task.Status is RemediationStatus.InProgress or RemediationStatus.Reopened && Task.ProgressPercent > 0;
    public double Fraction => Task.ProgressPercent / 100.0;
    public string ProgressText => $"{Task.ProgressPercent}%";
    public string StateText => Task.Status switch
    {
        RemediationStatus.PendingVerification => "Awaiting evidence and approval",
        RemediationStatus.Resolved => "Verification evidence approved",
        RemediationStatus.AcceptedRisk => Task.RiskReviewDue is { } r ? $"Review {r.ToString("d MMM yyyy", CultureInfo.GetCultureInfo("en-US"))}" : "Accepted risk",
        _ => IsOverdue ? "Overdue" : string.Empty,
    };

    public string StateTone => Task.Status switch
    {
        RemediationStatus.Resolved => "success",
        RemediationStatus.PendingVerification => "info",
        RemediationStatus.AcceptedRisk => "neutral",
        _ => "error",
    };

    public bool HasState => StateText.Length > 0;
}

public sealed class RemediationColumnViewModel(RemediationStatus status, IEnumerable<RemediationCardViewModel> cards)
{
    public RemediationStatus Status { get; } = status;
    public string Title => RemediationWorkflow.Label(Status);
    public IReadOnlyList<RemediationCardViewModel> Cards { get; } = cards.ToList();
    public string Count => Cards.Count.ToString(CultureInfo.InvariantCulture);
    public bool IsEmpty => Cards.Count == 0;
}

/// <summary>18 · Papan remediasi per proyek: satu kolom per status.</summary>
public sealed partial class RemediationBoardViewModel(RemediationService remediation, IProjectRepository projects, IClock clock, INavigationService navigation) : PageViewModel
{
    private bool _loading;

    public override string Title => "Remediation";
    public override string NavKey => "remediation";

    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public ObservableCollection<RemediationColumnViewModel> Columns { get; } = [];

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _summary = string.Empty;

    protected override async Task OnLoadAsync(object? parameter)
    {
        _loading = true;
        ProjectOptions.Clear();
        foreach (var p in await projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        SelectedProject = ProjectOptions.FirstOrDefault(o => o.Id == parameter as string) ?? ProjectOptions.FirstOrDefault();
        _loading = false;
        await RefreshAsync().ConfigureAwait(true);
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value)
    {
        if (!_loading)
        {
            _ = RefreshAsync();
        }
    }

    private async Task RefreshAsync()
    {
        Columns.Clear();
        if (SelectedProject?.Id is not { } projectId)
        {
            IsEmpty = true;
            Summary = "Choose a project.";
            return;
        }
        var today = clock.Today;
        var tasks = await remediation.ListAsync(projectId).ConfigureAwait(true);
        foreach (var status in RemediationWorkflow.Board)
        {
            Columns.Add(new RemediationColumnViewModel(status, tasks.Where(t => t.Status == status).Select(t => new RemediationCardViewModel(t, today))));
        }
        IsEmpty = tasks.Count == 0;
        Summary = tasks.Count == 0 ? string.Empty
            : $"{Counted.Of(tasks.Count, "item")} · {tasks.Count(t => t.Status == RemediationStatus.Resolved)} resolved · {tasks.Count(t => RemediationWorkflow.IsOverdue(t.Status, t.DueDate, today))} overdue";
    }

    [RelayCommand]
    private Task NewTaskAsync() => SelectedProject?.Id is { } p ? navigation.NavigateAsync<RemediationTaskViewModel>(new RemediationTarget(p, null)) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenAsync(RemediationCardViewModel? card) => card is null ? Task.CompletedTask : navigation.NavigateAsync<RemediationTaskViewModel>(new RemediationTarget(card.Task.ProjectId, card.Id));
}

public sealed record RemediationTarget(string ProjectId, string? TaskId);

public sealed partial class LinkChoiceViewModel(LinkableFinding finding) : ObservableObject
{
    public LinkableFinding Finding { get; } = finding;
    public string Label => $"{Finding.DisplayKey} · {Finding.Title}";
    public string SeverityText => Labels.ForSeverity(Finding.Severity).Text;
    public string SeverityTone => Labels.ForSeverity(Finding.Severity).Tone;
    public string ValidationText => ValidationPolicy.Label(Finding.Validation);

    [ObservableProperty] private bool _isSelected;
}

public sealed partial class VerificationEvidenceViewModel(string findingId, string label, string evidenceId, string summary) : ObservableObject
{
    public string FindingId { get; } = findingId;
    public string FindingLabel { get; } = label;
    public string EvidenceId { get; } = evidenceId;
    public string Summary { get; } = summary;

    [ObservableProperty] private bool _isSelected;
}

public sealed record HistoryRowViewModel(string When, string Text, string Reason, string Who);

/// <summary>
/// Detail item remediasi: buat/ubah, kaitkan temuan tervalidasi, catatan dan progres, perubahan status, verifikasi
/// berbukti dengan persetujuan analis, buka kembali, dan riwayat status.
/// </summary>
public sealed partial class RemediationTaskViewModel(
    RemediationService remediation,
    IEvidenceRepository evidence,
    EvidenceService evidenceService,
    UiErrorHandler errors,
    INavigationService navigation) : PageViewModel
{
    private string _projectId = string.Empty;

    public override string Title => IsNew ? "New remediation item" : "Remediation items";
    public override string NavKey => "remediation";

    public static IReadOnlyList<ChoiceOption<RemediationPriority>> Priorities { get; } =
        Enum.GetValues<RemediationPriority>().Select(p => new ChoiceOption<RemediationPriority>(p, RemediationWorkflow.Label(p))).ToList();

    public ObservableCollection<LinkChoiceViewModel> LinkChoices { get; } = [];
    public ObservableCollection<RemediationFindingView> Findings { get; } = [];
    public ObservableCollection<ChoiceOption<RemediationStatus>> NextStatuses { get; } = [];
    public ObservableCollection<VerificationEvidenceViewModel> VerificationEvidence { get; } = [];
    public ObservableCollection<HistoryRowViewModel> History { get; } = [];
    public ObservableCollection<HistoryRowViewModel> Notes { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Title), nameof(IsExisting))] private bool _isNew = true;
    [ObservableProperty] private RemediationDetail? _detail;
    [ObservableProperty] private string _taskTitle = string.Empty;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _assignee = string.Empty;
    [ObservableProperty] private ChoiceOption<RemediationPriority> _priority = Priorities[2];
    [ObservableProperty] private DateTime? _dueDate;
    [ObservableProperty] private string _noteText = string.Empty;
    [ObservableProperty] private decimal? _progress;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NeedsRiskFields), nameof(StatusHint))] private ChoiceOption<RemediationStatus>? _nextStatus;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(StatusHint))] private string _statusReason = string.Empty;
    [ObservableProperty] private string _riskOwner = string.Empty;
    [ObservableProperty] private DateTime? _riskReviewOn;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VerificationHint))] private string _verificationStatement = string.Empty;
    [ObservableProperty] private string _newEvidenceFinding = string.Empty;

    public bool IsExisting => !IsNew;
    public bool NoLinkChoices => LinkChoices.Count == 0;
    public bool CanVerify => Detail?.Task.Status == RemediationStatus.PendingVerification;
    public bool IsClosed => Detail is { } d && RemediationWorkflow.IsClosed(d.Task.Status);
    public bool NeedsRiskFields => NextStatus?.Value == RemediationStatus.AcceptedRisk;
    public string StatusText => Detail is { } d ? RemediationWorkflow.Label(d.Task.Status) : "New";
    public string StatusTone => Detail is { } d ? DashboardViewModel.RemediationTone(d.Task.Status) : "neutral";
    public string ProgressText => Detail is { } d ? $"Progress {d.Task.ProgressPercent}%" : string.Empty;
    public double ProgressFraction => (Detail?.Task.ProgressPercent ?? 0) / 100.0;

    public string StatusHint => NextStatus is null ? "Choose the next status. Resolved is only reached through the verification below."
        : $"Reason must be at least {RemediationWorkflow.MinimumReasonLength(NextStatus.Value)} characters ({StatusReason.Trim().Length} now)."
          + (NeedsRiskFields ? " Accepted risk requires an owner and a review date; related findings are recorded as accepted risk." : string.Empty)
          + (NextStatus.Value == RemediationStatus.Reopened ? " Related findings return to Confirmed." : string.Empty);

    public string VerificationHint =>
        $"Choose at least one piece of post-fix evidence for every finding, then describe what you checked (at least {RemediationWorkflow.ImportantReasonLength} characters, {VerificationStatement.Trim().Length} now). "
        + "Your approval records a Fix verified validation decision for every finding.";

    protected override async Task OnLoadAsync(object? parameter)
    {
        var target = parameter as RemediationTarget ?? throw new ArgumentException("The remediation target does not exist.", nameof(parameter));
        _projectId = target.ProjectId;
        IsNew = target.TaskId is null;
        if (target.TaskId is { } id)
        {
            Show(await remediation.GetAsync(id).ConfigureAwait(true));
        }
        await LoadLinkChoicesAsync().ConfigureAwait(true);
    }

    private async Task LoadLinkChoicesAsync()
    {
        LinkChoices.Clear();
        foreach (var f in await remediation.LinkableFindingsAsync(_projectId, Detail?.Task.Id).ConfigureAwait(true))
        {
            if (!f.AlreadyLinked)
            {
                LinkChoices.Add(new LinkChoiceViewModel(f));
            }
        }
        OnPropertyChanged(nameof(NoLinkChoices));
    }

    private void Show(RemediationDetail detail)
    {
        Detail = detail;
        var t = detail.Task;
        TaskTitle = t.Title;
        Description = t.Description ?? string.Empty;
        Assignee = t.Assignee ?? string.Empty;
        Priority = Priorities.First(p => p.Value == t.Priority);
        DueDate = t.DueDate is { } d ? d.ToDateTime(TimeOnly.MinValue) : null;
        Findings.Clear();
        foreach (var f in t.Findings)
        {
            Findings.Add(f);
        }
        NextStatuses.Clear();
        foreach (var s in RemediationWorkflow.NextManual(t.Status))
        {
            NextStatuses.Add(new ChoiceOption<RemediationStatus>(s, RemediationWorkflow.Label(s)));
        }
        NextStatus = null;
        StatusReason = string.Empty;
        Progress = t.ProgressPercent;
        var culture = CultureInfo.GetCultureInfo("en-US");
        History.Clear();
        foreach (var h in detail.History.Reverse())
        {
            History.Add(new HistoryRowViewModel(h.ChangedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", culture),
                h.From is { } f ? $"{RemediationWorkflow.Label(f)} → {RemediationWorkflow.Label(h.To)}" : RemediationWorkflow.Label(h.To), h.Reason, h.ChangedBy));
        }
        Notes.Clear();
        foreach (var n in detail.Notes.Reverse())
        {
            Notes.Add(new HistoryRowViewModel(n.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", culture), n.ProgressPercent is { } p ? $"Progress {p}%" : "Notes", n.Body, n.Author));
        }
        _ = LoadVerificationEvidenceAsync();
        OnPropertyChanged(nameof(CanVerify));
        OnPropertyChanged(nameof(IsClosed));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusTone));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ProgressFraction));
    }

    private async Task LoadVerificationEvidenceAsync()
    {
        VerificationEvidence.Clear();
        if (Detail is not { } d || d.Task.Status != RemediationStatus.PendingVerification)
        {
            return;
        }
        foreach (var f in d.Task.Findings)
        {
            foreach (var e in await evidence.ListAsync(new EvidenceQuery { FindingId = f.FindingId }).ConfigureAwait(true))
            {
                VerificationEvidence.Add(new VerificationEvidenceViewModel(f.FindingId, f.DisplayKey, e.Id, $"{e.Summary ?? e.Id} · {e.CreatedAt.ToLocalTime():d MMM yyyy}"));
            }
        }
    }

    private DateOnly? Due => DueDate is { } d ? DateOnly.FromDateTime(d) : null;

    [RelayCommand]
    private async Task SaveAsync()
    {
        RemediationDetail? result = null;
        if (IsNew)
        {
            var selected = LinkChoices.Where(c => c.IsSelected).Select(c => c.Finding.FindingId).ToList();
            await errors.RunAsync(async () => result = await remediation.CreateAsync(new NewRemediationTask(_projectId, TaskTitle, Description, Assignee, Priority.Value, Due, selected))
                .ConfigureAwait(true), "Remediation item created.").ConfigureAwait(true);
        }
        else
        {
            await errors.RunAsync(async () => result = await remediation.UpdateDetailsAsync(new RemediationDetailsUpdate(Detail!.Task.Id, TaskTitle, Description, Assignee, Priority.Value, Due))
                .ConfigureAwait(true), "Changes saved.").ConfigureAwait(true);
        }
        if (result is not null)
        {
            IsNew = false;
            Show(result);
            await LoadLinkChoicesAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task LinkSelectedAsync()
    {
        var selected = LinkChoices.Where(c => c.IsSelected).Select(c => c.Finding.FindingId).ToList();
        if (Detail is null || selected.Count == 0)
        {
            return;
        }
        RemediationDetail? result = null;
        if (await errors.RunAsync(async () => result = await remediation.LinkAsync(Detail.Task.Id, selected).ConfigureAwait(true), "Findings linked.").ConfigureAwait(true))
        {
            Show(result!);
            await LoadLinkChoicesAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task UnlinkAsync(RemediationFindingView? finding)
    {
        if (Detail is null || finding is null)
        {
            return;
        }
        RemediationDetail? result = null;
        if (await errors.RunAsync(async () => result = await remediation.UnlinkAsync(Detail.Task.Id, finding.FindingId).ConfigureAwait(true), "Finding removed from the item.").ConfigureAwait(true))
        {
            Show(result!);
            await LoadLinkChoicesAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task AddNoteAsync()
    {
        if (Detail is null)
        {
            return;
        }
        int? progress = Progress is { } p && (int)p != Detail.Task.ProgressPercent ? (int)p : null;
        RemediationDetail? result = null;
        if (await errors.RunAsync(async () => result = await remediation.AddNoteAsync(Detail.Task.Id, NoteText, progress).ConfigureAwait(true), "Note saved.").ConfigureAwait(true))
        {
            NoteText = string.Empty;
            Show(result!);
        }
    }

    [RelayCommand]
    private async Task ChangeStatusAsync()
    {
        if (Detail is null || NextStatus is null)
        {
            return;
        }
        var review = RiskReviewOn is { } r ? DateOnly.FromDateTime(r) : (DateOnly?)null;
        var owner = string.IsNullOrWhiteSpace(RiskOwner) ? null : RiskOwner.Trim();
        RemediationDetail? result = null;
        if (await errors.RunAsync(async () => result = await remediation.ChangeStatusAsync(new RemediationStatusChange(Detail.Task.Id, NextStatus.Value, StatusReason, review, owner)).ConfigureAwait(true),
            $"Status changed to {NextStatus.Label}.").ConfigureAwait(true))
        {
            Show(result!);
        }
    }

    [RelayCommand]
    private Task ApproveAsync() => VerifyAsync(VerificationOutcome.Approved);

    [RelayCommand]
    private Task RejectAsync() => VerifyAsync(VerificationOutcome.Rejected);

    private async Task VerifyAsync(VerificationOutcome outcome)
    {
        if (Detail is null)
        {
            return;
        }
        var byFinding = VerificationEvidence.Where(e => e.IsSelected).GroupBy(e => e.FindingId)
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<string>)g.Select(e => e.EvidenceId).ToList());
        RemediationDetail? result = null;
        if (await errors.RunAsync(async () => result = await remediation.VerifyAsync(new RemediationVerificationCommand(Detail.Task.Id, outcome, VerificationStatement, byFinding)).ConfigureAwait(true),
            outcome == VerificationOutcome.Approved ? "Verification approved; the item is resolved and the findings are recorded as Fix verified." : "Verification rejected; the item returns to In progress.").ConfigureAwait(true))
        {
            VerificationStatement = string.Empty;
            Show(result!);
        }
    }

    /// <summary>Menambah catatan bukti uji ulang ke temuan terkait langsung dari layar verifikasi.</summary>
    [RelayCommand]
    private async Task AddRetestNoteAsync(RemediationFindingView? finding)
    {
        if (finding is null || string.IsNullOrWhiteSpace(NewEvidenceFinding))
        {
            return;
        }
        if (await errors.RunAsync(() => evidenceService.AddNoteAsync(finding.FindingId, NewEvidenceFinding, false), $"Retest evidence added to {finding.DisplayKey}.").ConfigureAwait(true))
        {
            NewEvidenceFinding = string.Empty;
            await LoadVerificationEvidenceAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private Task OpenFindingAsync(RemediationFindingView? finding) => finding is null ? Task.CompletedTask : navigation.NavigateAsync<FindingDetailViewModel>(finding.FindingId);

    [RelayCommand]
    private Task BackAsync() => navigation.NavigateAsync<RemediationBoardViewModel>(_projectId);

}
