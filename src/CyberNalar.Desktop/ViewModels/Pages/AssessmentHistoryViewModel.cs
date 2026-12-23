using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Desktop.Services;
using CyberNalar.Domain;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>Riwayat asesmen lintas proyek (atau satu proyek bila parameter berupa id proyek).</summary>
public sealed partial class AssessmentHistoryViewModel(IAssessmentRepository assessments, IProjectRepository projects, ImportService imports, INavigationService navigation) : PageViewModel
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

    [RelayCommand]
    private Task OpenProjectAsync(AssessmentItemViewModel? item) =>
        item is null ? Task.CompletedTask : navigation.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(item.ProjectId, ProjectTab.Assessments));
}

public sealed record ProjectFilterOption(string? Id, string Name)
{
    public static ProjectFilterOption AllProjects { get; } = new(null, "All projects");

    public override string ToString() => Name;
}
