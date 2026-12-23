using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Desktop.Services;
using CyberNalar.Domain;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record ProjectCardViewModel(ProjectSummary Summary, DateOnly Today)
{
    public string Id => Summary.Project.Id;
    public string Name => Summary.Project.Name;
    public string Owner => Summary.Project.Purpose is { Length: > 0 } p ? $"{Summary.Project.AssetOwner} · {p}" : Summary.Project.AssetOwner;
    public string StatusText => Summary.Project.IsArchived ? "Archived" : "Active";
    public string Counts => $"{Counted.Of(Summary.AssetCount, "asset")} · {Counted.Of(Summary.AssessmentCount, "assessment")} · {Counted.Of(Summary.FindingCount, "finding")}";

    public string AuthorizationText => Summary.AuthorizationValidUntil switch
    {
        null => "No active authorization",
        var until when !Summary.HasActiveAuthorization && until < Today => $"Permission expired {until:d MMM yyyy}",
        var until when !Summary.HasActiveAuthorization => $"Permission takes effect later (until {until:d MMM yyyy})",
        var until when until.Value.DayNumber - Today.DayNumber <= 7 => $"Permission expires in {Counted.Of(until.Value.DayNumber - Today.DayNumber, "day")}",
        var until => $"Permission valid until {until:d MMM yyyy}",
    };

    public string AuthorizationTone => Summary.Project.IsArchived ? "neutral"
        : !Summary.HasActiveAuthorization ? "error"
        : Summary.AuthorizationValidUntil is { } u && u.DayNumber - Today.DayNumber <= 7 ? "warning" : "success";
}

public sealed partial class ProjectListViewModel(IProjectRepository projects, IClock clock, INavigationService navigation) : PageViewModel
{
    public override string Title => "Projects";
    public override string NavKey => "projects";

    public ObservableCollection<ProjectCardViewModel> Projects { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowingArchived))]
    private ProjectFilter _filter = ProjectFilter.Active;

    [ObservableProperty]
    private int _activeCount;

    [ObservableProperty]
    private int _archivedCount;

    public bool ShowingArchived => Filter == ProjectFilter.Archived;

    public bool IsEmpty => !IsLoading && Projects.Count == 0;

    protected override async Task OnLoadAsync(object? parameter)
    {
        var all = await projects.ListAsync(ProjectFilter.All).ConfigureAwait(true);
        ActiveCount = all.Count(p => !p.Project.IsArchived);
        ArchivedCount = all.Count - ActiveCount;
        Projects.Clear();
        foreach (var p in all.Where(p => p.Project.IsArchived == (Filter == ProjectFilter.Archived)))
        {
            Projects.Add(new ProjectCardViewModel(p, clock.Today));
        }
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private async Task ShowActiveAsync()
    {
        Filter = ProjectFilter.Active;
        await LoadAsync(null).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ShowArchivedAsync()
    {
        Filter = ProjectFilter.Archived;
        await LoadAsync(null).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task NewProjectAsync() => navigation.NavigateAsync<ProjectEditorViewModel>();

    [RelayCommand]
    private Task OpenAsync(ProjectCardViewModel? card) =>
        card is null ? Task.CompletedTask : navigation.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(card.Id, ProjectTab.Overview));
}
