using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Domain;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>Riwayat asesmen lintas proyek (atau satu proyek bila parameter berupa id proyek).</summary>
public sealed partial class AssessmentHistoryViewModel(IAssessmentRepository assessments, IProjectRepository projects, ImportService imports, INavigationService navigation,
    AssessmentService assessmentService, DialogService dialogs, NotificationService notifications, UiErrorHandler errors, ImportCoordinator importRun, ScanCoordinator scanRun) : PageViewModel
{
    private List<AssessmentItemViewModel> _all = [];

    public override string Title => "Assessment";
    public override string NavKey => "assessments";

    public ObservableCollection<AssessmentItemViewModel> Items { get; } = [];
    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private bool _hasActiveProjects;

    public bool IsEmpty => !IsLoading && Items.Count == 0;
    public bool HasNoAssessments => _all.Count == 0;
    public string Summary => $"{Items.Count} of {Counted.Of(_all.Count, "assessment")}";

    protected override async Task OnLoadAsync(object? parameter)
    {
        var projectList = await projects.ListAsync(ProjectFilter.All).ConfigureAwait(true);
        HasActiveProjects = projectList.Any(p => !p.Project.IsArchived);
        ProjectOptions.Clear();
        ProjectOptions.Add(ProjectFilterOption.AllProjects);
        foreach (var p in projectList)
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        var sources = (await imports.HistoryAsync(null, null).ConfigureAwait(true)).ToLookup(s => s.AssessmentId);
        _all = (await assessments.ListAsync(null).ConfigureAwait(true))
            .Select(s => new AssessmentItemViewModel(s) { Imports = sources[s.Assessment.Id].Select(i => new ImportSourceItemViewModel(i)).ToList() })
            .ToList();
        SelectedProject = ProjectOptions.FirstOrDefault(o => o.Id == parameter as string) ?? ProjectFilterOption.AllProjects;
        Apply();
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value) => Apply();

    partial void OnSearchChanged(string value) => Apply();

    private void Apply()
    {
        var text = Search.Trim();
        Items.Clear();
        foreach (var item in _all.Where(a => (SelectedProject?.Id is null || a.ProjectId == SelectedProject.Id)
                     && (text.Length == 0 || a.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || a.ProjectName.Contains(text, StringComparison.OrdinalIgnoreCase))))
        {
            Items.Add(item);
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoAssessments));
        OnPropertyChanged(nameof(Summary));
    }

    [RelayCommand]
    private Task NewAssessmentAsync() => navigation.NavigateAsync<AssessmentEditorViewModel>(SelectedProject?.Id);

    [RelayCommand]
    private Task OpenFindingsAsync(AssessmentItemViewModel? item) =>
        item is null ? Task.CompletedTask : navigation.NavigateAsync<FindingsViewModel>(new FindingsArgs(item.ProjectId, item.AssessmentId));

    [RelayCommand]
    private Task ImportAsync(AssessmentItemViewModel? item) =>
        item is null ? Task.CompletedTask : navigation.NavigateAsync<ImportViewModel>(item.AssessmentId);

    /// <summary>Hapus permanen setelah konfirmasi; ditolak bila data dipakai di luar asesmen ini atau proses masih berjalan.</summary>
    [RelayCommand]
    private async Task DeleteAsync(AssessmentItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }
        if ((importRun.IsRunning && importRun.AssessmentId == item.AssessmentId) || (scanRun.IsRunning && scanRun.AssessmentId == item.AssessmentId))
        {
            notifications.Error($"\"{item.Name}\" has an import or scan running. Stop it or wait until it finishes, then delete.");
            return;
        }
        AssessmentDeletionPreview? preview = null;
        if (!await errors.RunAsync(async () => preview = await assessmentService.PreviewDeletionAsync(item.AssessmentId).ConfigureAwait(true)).ConfigureAwait(true) || preview is null)
        {
            return;
        }
        if (!preview.CanDelete)
        {
            notifications.Error($"\"{item.Name}\" cannot be deleted. {string.Join(" ", preview.Blockers)}");
            return;
        }
        var what = preview.SourceCount == 0 && preview.FindingCount == 0
            ? "It has no imports or findings."
            : $"This also deletes {Counted.Of(preview.SourceCount, "imported report")}, {Counted.Of(preview.FindingCount, "finding")} first seen in it (with their validation decisions, AI analyses and risk scores) and {Counted.Of(preview.ScanRunCount, "scan record")}.";
        var message = $"\"{preview.Name}\" will be deleted permanently. {what} The audit log keeps a record of the deletion. This cannot be undone; make a backup first if you may need the data (Settings > Backup).";
        if (!await dialogs.ConfirmAsync("Delete assessment?", message, "Delete permanently", destructive: true).ConfigureAwait(true))
        {
            return;
        }
        if (await errors.RunAsync(() => assessmentService.DeleteAsync(item.AssessmentId)).ConfigureAwait(true))
        {
            _all.Remove(item);
            Apply();
            notifications.Success($"Assessment \"{preview.Name}\" deleted.");
        }
    }

    [RelayCommand]
    private Task OpenProjectAsync(AssessmentItemViewModel? item) =>
        item is null ? Task.CompletedTask : navigation.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(item.ProjectId, ProjectTab.Assessments));
}

public sealed record ProjectFilterOption(string? Id, string Name)
{
    public static ProjectFilterOption AllProjects { get; } = new(null, "All projects");

    public override string ToString() => Name;
}
