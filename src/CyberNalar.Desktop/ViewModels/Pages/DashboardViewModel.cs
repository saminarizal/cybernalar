using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Desktop.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record MetricViewModel(string Label, string Value, string Note);

public sealed record BarViewModel(string Label, int Value, string Tone, double Fraction)
{
    public string ValueText => Value.ToString(CultureInfo.InvariantCulture);
}

public sealed record PriorityItemViewModel(DashboardPriority Item)
{
    public string SeverityText => Labels.ForSeverity(Item.Severity).Text;
    public string SeverityTone => Labels.ForSeverity(Item.Severity).Tone;
    public string Title => $"{Item.DisplayKey} · {Item.Title}";
    public string Score => $"#{Item.Rank}";
    public string FindingId => Item.FindingId;
}

public sealed record ActivityViewModel(DashboardActivity Item)
{
    public string When => Item.At.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.GetCultureInfo("en-US"));
    public string Text => DashboardViewModel.ActionLabel(Item.Action) + (Item.ProjectName is { } p ? $" · {p}" : string.Empty);
}

/// <summary>
/// 05 · Ikhtisar dari data tersimpan (tidak ada angka tertanam). Tanpa data, menampilkan langkah berikutnya.
/// Filter proyek: semua proyek atau satu proyek (bawaan: proyek aktif di sidebar).
/// </summary>
public sealed partial class DashboardViewModel(IDashboardQueries dashboard, IProjectRepository projects, IWorkspaceManager workspaces, IClock clock, INavigationService navigation)
    : PageViewModel
{
    private bool _loading;

    public override string Title => "Overview";
    public override string NavKey => "dashboard";

    public string Subtitle => workspaces.Current is { } w
        ? $"{SelectedProject?.Name ?? "Semua proyek"} · workspace {w.Name} · all numbers from the local database"
        : string.Empty;

    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public ObservableCollection<MetricViewModel> Metrics { get; } = [];
    public ObservableCollection<BarViewModel> SeverityBars { get; } = [];
    public ObservableCollection<BarViewModel> ValidationBars { get; } = [];
    public ObservableCollection<BarViewModel> RemediationBars { get; } = [];
    public ObservableCollection<MetricViewModel> Coverage { get; } = [];
    public ObservableCollection<MetricViewModel> AiStatus { get; } = [];
    public ObservableCollection<PriorityItemViewModel> Priorities { get; } = [];
    public ObservableCollection<ActivityViewModel> Activity { get; } = [];

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] private bool _hasProjects;
    [ObservableProperty] private bool _hasFindings;
    [ObservableProperty] private bool _hasRemediation;
    [ObservableProperty] private bool _hasPriorities;
    [ObservableProperty] private string? _authorizationWarning;
    [ObservableProperty] private string _remediationHeadline = string.Empty;
    [ObservableProperty] private string _severityHeadline = "Open findings by severity";
    [ObservableProperty] private string _validationHeadline = string.Empty;
    [ObservableProperty] private string _activityNote = string.Empty;

    protected override async Task OnLoadAsync(object? parameter)
    {
        _loading = true;
        ProjectOptions.Clear();
        ProjectOptions.Add(new ProjectFilterOption(null, "All projects"));
        foreach (var p in await projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        SelectedProject = ProjectOptions.FirstOrDefault(o => o.Id == parameter as string) ?? ProjectOptions[0];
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
        var s = await dashboard.GetAsync(SelectedProject?.Id, clock.Today).ConfigureAwait(true);
        HasProjects = s.ActiveProjects > 0;
        HasFindings = s.FindingCount > 0;
        var notValidated = s.ByValidation.Where(kv => !ValidationPolicy.IsDecided(kv.Key)).Sum(kv => kv.Value);
        var confirmed = s.ByValidation.GetValueOrDefault(ValidationStatus.Confirmed);
        var tasks = s.RemediationByStatus.Values.Sum();
        var resolved = s.RemediationByStatus.GetValueOrDefault(RemediationStatus.Resolved);

        Metrics.Clear();
        Metrics.Add(new("Open findings", Format(s.Unresolved), $"of {Counted.Of(s.FindingCount, "finding")} · {Counted.Of(s.AssessmentCount, "assessment")}"));
        Metrics.Add(new("Confirmed", Format(confirmed), "human decision, not yet fixed"));
        Metrics.Add(new("Not validated", Format(notValidated), "awaiting analyst review"));
        Metrics.Add(new("Remediation resolved", Format(resolved), tasks == 0 ? "no remediation items yet" : $"of {Counted.Of(tasks, "item")} · {Format(s.RemediationOverdue)} overdue"));

        SeverityBars.Clear();
        var sevMax = Math.Max(1, s.UnresolvedBySeverity.Values.DefaultIfEmpty(0).Max());
        foreach (var sev in new[] { Severity.Critical, Severity.High, Severity.Medium, Severity.Low, Severity.Info })
        {
            var count = s.UnresolvedBySeverity.GetValueOrDefault(sev);
            var (text, tone) = Labels.ForSeverity(sev);
            SeverityBars.Add(new BarViewModel(text, count, tone, (double)count / sevMax));
        }
        var top = s.UnresolvedBySeverity.Where(kv => kv.Key is Severity.Critical or Severity.High).Sum(kv => kv.Value);
        SeverityHeadline = s.Unresolved == 0 ? "No open findings" : $"{Format(top)} of {Format(s.Unresolved)} open findings are critical or high severity";

        ValidationBars.Clear();
        var valMax = Math.Max(1, s.ByValidation.Values.DefaultIfEmpty(0).Max());
        foreach (var (status, count) in s.ByValidation.OrderByDescending(kv => kv.Value))
        {
            var (text, tone, _) = Labels.ForValidation(status);
            ValidationBars.Add(new BarViewModel(text, count, tone, (double)count / valMax));
        }
        ValidationHeadline = s.FindingCount == 0 ? "No findings yet" : $"{Percent(s.Coverage.FindingsDecided, s.FindingCount)} of findings decided by analysts";

        RemediationBars.Clear();
        HasRemediation = tasks > 0;
        foreach (var status in RemediationWorkflow.Board)
        {
            var count = s.RemediationByStatus.GetValueOrDefault(status);
            RemediationBars.Add(new BarViewModel(RemediationWorkflow.Label(status), count, RemediationTone(status), tasks == 0 ? 0 : (double)count / tasks));
        }
        RemediationHeadline = tasks == 0 ? "No remediation items yet" : $"{Percent(resolved, tasks)} of remediation items resolved with verification";

        Coverage.Clear();
        Coverage.Add(new("Assets with tool results", $"{Format(s.Coverage.AssetsWithImports)}/{Format(s.Coverage.Assets)}", Percent(s.Coverage.AssetsWithImports, s.Coverage.Assets)));
        Coverage.Add(new("Assessments with imports", $"{Format(s.Coverage.AssessmentsWithImports)}/{Format(s.Coverage.Assessments)}", Percent(s.Coverage.AssessmentsWithImports, s.Coverage.Assessments)));
        Coverage.Add(new("Findings decided", $"{Format(s.Coverage.FindingsDecided)}/{Format(s.Coverage.Findings)}", Percent(s.Coverage.FindingsDecided, s.Coverage.Findings)));

        AiStatus.Clear();
        AiStatus.Add(new("Findings analyzed by AI", $"{Format(s.Ai.FindingsAnalyzed)}/{Format(s.FindingCount)}", $"{Counted.Of(s.Ai.Analyses, "analysis", "analyses")} saved"));
        AiStatus.Add(new("Reviewed by analyst", Format(s.Ai.Reviewed), "analysis with human review"));
        AiStatus.Add(new("Latest hypothesis", Hypotheses(s.Ai.LatestLabels), "hypothesis, not evidence"));
        AiStatus.Add(new("Data leaving the device", Format(s.Ai.DataLeftDevice), s.Ai.DataLeftDevice == 0 ? "all analysis local" : "with project consent"));

        Priorities.Clear();
        foreach (var p in s.TopPriorities)
        {
            Priorities.Add(new PriorityItemViewModel(p));
        }
        HasPriorities = Priorities.Count > 0;

        Activity.Clear();
        foreach (var a in s.Activity)
        {
            Activity.Add(new ActivityViewModel(a));
        }
        ActivityNote = $"{Format(s.ActivityLast7Days)} activities recorded in the audit trail in the last 7 days";

        AuthorizationWarning = s.ExpiringAuthorizations.Count switch
        {
            0 => null,
            1 => $"The {s.ExpiringAuthorizations[0].ProjectName} authorization expires in {Counted.Of(s.ExpiringAuthorizations[0].DaysRemaining, "day")}. Imports are rejected after {s.ExpiringAuthorizations[0].ValidUntil:d MMM yyyy}.",
            var n => $"{n} project authorizations expire within 14 days. Renew them on each project's page.",
        };
        OnPropertyChanged(nameof(Subtitle));
    }

    [RelayCommand]
    private Task NewProjectAsync() => navigation.NavigateAsync<ProjectEditorViewModel>();

    [RelayCommand]
    private Task OpenProjectsAsync() => navigation.NavigateAsync<ProjectListViewModel>();

    [RelayCommand]
    private Task OpenImportAsync() => navigation.NavigateAsync<ImportViewModel>();

    [RelayCommand]
    private Task OpenRemediationAsync() => navigation.NavigateAsync<RemediationBoardViewModel>(SelectedProject?.Id);

    [RelayCommand]
    private Task OpenFindingAsync(PriorityItemViewModel? item) => item is null ? Task.CompletedTask : navigation.NavigateAsync<FindingDetailViewModel>(item.FindingId);

    public static string RemediationTone(RemediationStatus status) => status switch
    {
        RemediationStatus.Resolved => "success",
        RemediationStatus.PendingVerification => "warning",
        RemediationStatus.InProgress => "info",
        RemediationStatus.Reopened => "error",
        _ => "neutral",
    };

    public static string ActionLabel(string action) => action switch
    {
        "import.completed" => "Tool results imported",
        "validation.decided" => "Validation decision",
        "remediation.created" => "Remediation item created",
        "remediation.status_changed" => "Remediation status changed",
        "remediation.verified" => "Remediation verified",
        "remediation.verification_rejected" => "Remediation verification rejected",
        "remediation.reopened" => "Remediation reopened",
        "remediation.note_added" => "Remediation notes",
        "report.version_generated" => "Report version created",
        "report.exported" => "Report exported",
        "report.created" => "Report created",
        "ai.analysis.created" => "AI analysis",
        "ai.analysis.reviewed" => "AI analysis review",
        "priority.ranked" => "Priority ranking calculated",
        "evidence.added" => "Evidence added",
        "project.created" => "Project created",
        _ => action,
    };

    private static string Hypotheses(IReadOnlyDictionary<string, int> labels)
    {
        if (labels.Count == 0)
        {
            return "—";
        }
        var tp = labels.GetValueOrDefault("likely_true_positive");
        var fp = labels.GetValueOrDefault("likely_false_positive");
        var other = labels.Values.Sum() - tp - fp;
        return $"{Format(tp)} TP · {Format(fp)} FP · {Format(other)} other";
    }

    private static string Percent(int part, int total) => total == 0 ? "—" : ((double)part / total).ToString("P0", CultureInfo.GetCultureInfo("en-US"));

    private static string Format(int n) => n.ToString("N0", CultureInfo.GetCultureInfo("en-US"));
}
