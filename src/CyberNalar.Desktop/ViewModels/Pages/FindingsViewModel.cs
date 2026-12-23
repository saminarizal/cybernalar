using System.Collections.ObjectModel;
using CyberNalar.Domain;
// Beberapa nilai awal ditulis langsung ke field agar handler perubahan (kueri ulang) tidak terpicu saat pemuatan.
#pragma warning disable MVVMTK0034
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>Parameter navigasi daftar temuan: proyek dan (opsional) asesmen.</summary>
public sealed record FindingsArgs(string? ProjectId, string? AssessmentId);

/// <summary>
/// Manajemen kerentanan: daftar temuan dari basis data dengan filter (severity, status, jenis, alat, asal),
/// pencarian, urutan, pengelompokan, dan halaman. Temuan hanya berasal dari hasil alat yang diimpor; daftar
/// kosong menampilkan penjelasan, bukan data contoh. Hasil alat dan keputusan analis dibedakan di kolom Validasi.
/// </summary>
public sealed partial class FindingsViewModel(IFindingQueries findings, IProjectRepository projects, INavigationService navigation) : PageViewModel, IDisposable
{
    private const int PageSize = 50;
    private CancellationTokenSource? _pendingSearch;

    public override string Title => "Findings";
    public override string NavKey => "findings";

    public ObservableCollection<object> Items { get; } = [];
    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public IReadOnlyList<SeverityFilterOption> SeverityOptions => SeverityFilterOption.All;
    public IReadOnlyList<ValidationFilterOption> ValidationOptions => ValidationFilterOption.All;
    public IReadOnlyList<Choice<Domain.Findings.FindingType?>> TypeOptions => Choices.Types;
    public IReadOnlyList<Choice<FindingOrigin>> OriginOptions => Choices.Origins;
    public IReadOnlyList<Choice<FindingSort>> SortOptions => Choices.Sorts;
    public IReadOnlyList<Choice<FindingGrouping>> GroupOptions => Choices.Groupings;
    public ObservableCollection<string> ToolOptions { get; } = [];
    public ObservableCollection<FindingGroupRowViewModel> Groups { get; } = [];

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] private SeverityFilterOption _selectedSeverity = SeverityFilterOption.All[0];
    [ObservableProperty] private ValidationFilterOption _selectedValidation = ValidationFilterOption.All[0];
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private int _total;
    [ObservableProperty] private int _offset;
    [ObservableProperty] private object? _selected;
    [ObservableProperty] private Choice<Domain.Findings.FindingType?> _selectedType = Choices.Types[0];
    [ObservableProperty] private Choice<FindingOrigin> _selectedOrigin = Choices.Origins[0];
    [ObservableProperty] private Choice<FindingSort> _selectedSort = Choices.Sorts[0];
    [ObservableProperty] private Choice<FindingGrouping> _selectedGroup = Choices.Groupings[0];
    [ObservableProperty] private string _selectedTool = AllTools;
    [ObservableProperty] private string? _assessmentId;

    private const string AllTools = "All tools";

    public ObservableCollection<FilterChip> ActiveFilters { get; } = [];

    public bool IsEmpty => !IsLoading && Items.Count == 0;

    public void Dispose()
    {
        _pendingSearch?.Cancel();
        _pendingSearch?.Dispose();
    }
    public bool HasFilters => SelectedProject?.Id is not null || SelectedSeverity.Value is not null || SelectedValidation.Value is not null
        || SelectedType.Value is not null || SelectedOrigin.Value != FindingOrigin.All || SelectedTool != AllTools || AssessmentId is not null || Search.Trim().Length > 0;
    private int RowCount => Items.OfType<FindingItemViewModel>().Count();
    public string RangeText => Total == 0 ? "0 findings" : $"{Offset + 1}–{Offset + RowCount} of {Counted.Of(Total, "finding")}";
    public bool CanPrevious => Offset > 0;
    public bool CanNext => Offset + RowCount < Total;
    public bool HasGroups => Groups.Count > 0;

    protected override async Task OnLoadAsync(object? parameter)
    {
        ProjectOptions.Clear();
        ProjectOptions.Add(ProjectFilterOption.AllProjects);
        foreach (var p in await projects.ListAsync(ProjectFilter.All).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        var projectId = parameter is FindingsArgs args ? args.ProjectId : parameter as string;
        _assessmentId = (parameter as FindingsArgs)?.AssessmentId;
        _selectedProject = ProjectOptions.FirstOrDefault(o => o.Id == projectId) ?? ProjectFilterOption.AllProjects;
        OnPropertyChanged(nameof(SelectedProject));
        OnPropertyChanged(nameof(AssessmentId));
        await LoadToolsAsync().ConfigureAwait(true);
        await QueryAsync(0).ConfigureAwait(true);
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value) => _ = ReloadToolsAndQueryAsync();
    partial void OnSelectedTypeChanged(Choice<Domain.Findings.FindingType?> value) => _ = QueryAsync(0);
    partial void OnSelectedOriginChanged(Choice<FindingOrigin> value) => _ = QueryAsync(0);
    partial void OnSelectedSortChanged(Choice<FindingSort> value) => _ = QueryAsync(0);
    partial void OnSelectedGroupChanged(Choice<FindingGrouping> value) => _ = QueryAsync(0);
    partial void OnSelectedToolChanged(string value) => _ = QueryAsync(0);

    private async Task ReloadToolsAndQueryAsync()
    {
        await LoadToolsAsync().ConfigureAwait(true);
        await QueryAsync(0).ConfigureAwait(true);
    }

    private async Task LoadToolsAsync()
    {
        var current = _selectedTool;
        ToolOptions.Clear();
        ToolOptions.Add(AllTools);
        foreach (var tool in await findings.ToolsAsync(SelectedProject?.Id).ConfigureAwait(true))
        {
            ToolOptions.Add(tool);
        }
        _selectedTool = ToolOptions.Contains(current) ? current : AllTools;
        OnPropertyChanged(nameof(SelectedTool));
    }
    partial void OnSelectedSeverityChanged(SeverityFilterOption value) => _ = QueryAsync(0);
    partial void OnSelectedValidationChanged(ValidationFilterOption value) => _ = QueryAsync(0);

    partial void OnSearchChanged(string value)
    {
        _pendingSearch?.Cancel();
        _pendingSearch?.Dispose();
        var cts = _pendingSearch = new CancellationTokenSource();
        _ = DebouncedQueryAsync(cts.Token);
    }

    private async Task DebouncedQueryAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(250, token).ConfigureAwait(true);
            await QueryAsync(0).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal async Task QueryAsync(int offset)
    {
        var query = new FindingQuery
        {
            ProjectId = SelectedProject?.Id,
            AssessmentId = AssessmentId,
            Text = Search.Trim().Length > 0 ? Search.Trim() : null,
            Severities = SelectedSeverity.Value is { } s ? [s] : [],
            Types = SelectedType.Value is { } t ? [t] : [],
            Validation = SelectedValidation.Value,
            Origin = SelectedOrigin.Value,
            Tool = SelectedTool == AllTools ? null : SelectedTool,
            Sort = SelectedSort.Value,
            Grouping = SelectedGroup.Value,
            Offset = offset,
            Limit = PageSize,
        };
        var page = await findings.ListAsync(query).ConfigureAwait(true);
        var groups = await findings.GroupAsync(query).ConfigureAwait(true);
        Groups.Clear();
        foreach (var g in groups)
        {
            Groups.Add(new FindingGroupRowViewModel(g.Key, g.Label, g.Count));
        }
        Items.Clear();
        string? lastGroup = null;
        foreach (var item in page.Items)
        {
            if (query.Grouping != FindingGrouping.None && item.GroupKey != lastGroup)
            {
                lastGroup = item.GroupKey;
                var g = Groups.FirstOrDefault(x => x.Key == item.GroupKey);
                Items.Add(g ?? new FindingGroupRowViewModel(item.GroupKey, item.GroupKey, 0));
            }
            Items.Add(new FindingItemViewModel(item));
        }
        OnPropertyChanged(nameof(HasGroups));
        Total = page.Total;
        Offset = page.Offset;
        RefreshChips();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasFilters));
        OnPropertyChanged(nameof(RangeText));
        OnPropertyChanged(nameof(CanPrevious));
        OnPropertyChanged(nameof(CanNext));
    }

    private void RefreshChips()
    {
        ActiveFilters.Clear();
        if (SelectedProject?.Id is not null)
        {
            ActiveFilters.Add(new FilterChip(FilterKind.Project, SelectedProject.Name));
        }
        if (SelectedSeverity.Value is not null)
        {
            ActiveFilters.Add(new FilterChip(FilterKind.Severity, $"Severity {SelectedSeverity.Label}"));
        }
        if (SelectedValidation.Value is not null)
        {
            ActiveFilters.Add(new FilterChip(FilterKind.Validation, SelectedValidation.Label));
        }
        if (SelectedType.Value is not null)
        {
            ActiveFilters.Add(new FilterChip(FilterKind.Type, SelectedType.Label));
        }
        if (SelectedOrigin.Value != FindingOrigin.All)
        {
            ActiveFilters.Add(new FilterChip(FilterKind.Origin, SelectedOrigin.Label));
        }
        if (SelectedTool != AllTools)
        {
            ActiveFilters.Add(new FilterChip(FilterKind.Tool, $"Tool {SelectedTool}"));
        }
        if (AssessmentId is not null)
        {
            ActiveFilters.Add(new FilterChip(FilterKind.Assessment, "Selected assessment"));
        }
        if (Search.Trim().Length > 0)
        {
            ActiveFilters.Add(new FilterChip(FilterKind.Text, $"\"{Search.Trim()}\""));
        }
    }

    [RelayCommand]
    private void RemoveFilter(FilterChip? chip)
    {
        switch (chip?.Kind)
        {
            case FilterKind.Project: SelectedProject = ProjectFilterOption.AllProjects; break;
            case FilterKind.Severity: SelectedSeverity = SeverityFilterOption.All[0]; break;
            case FilterKind.Validation: SelectedValidation = ValidationFilterOption.All[0]; break;
            case FilterKind.Text: Search = string.Empty; break;
            case FilterKind.Type: SelectedType = Choices.Types[0]; break;
            case FilterKind.Origin: SelectedOrigin = Choices.Origins[0]; break;
            case FilterKind.Tool: SelectedTool = AllTools; break;
            case FilterKind.Assessment: AssessmentId = null; _ = QueryAsync(0); break;
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _selectedProject = ProjectFilterOption.AllProjects;
        _selectedSeverity = SeverityFilterOption.All[0];
        _selectedValidation = ValidationFilterOption.All[0];
        _search = string.Empty;
        _selectedType = Choices.Types[0];
        _selectedOrigin = Choices.Origins[0];
        _selectedTool = AllTools;
        _assessmentId = null;
        OnPropertyChanged(string.Empty);
        _ = QueryAsync(0);
    }

    [RelayCommand]
    private Task PreviousAsync() => QueryAsync(Math.Max(0, Offset - PageSize));

    [RelayCommand]
    private Task NextAsync() => QueryAsync(Offset + PageSize);

    [RelayCommand]
    private Task OpenAsync(object? row)
    {
        var item = row as FindingItemViewModel ?? Selected as FindingItemViewModel;
        return item is null ? Task.CompletedTask : navigation.NavigateAsync<FindingDetailViewModel>(item.Id);
    }

    [RelayCommand]
    private Task OpenProjectsAsync() => navigation.NavigateAsync<ProjectListViewModel>();
}

public enum FilterKind
{
    Project,
    Severity,
    Validation,
    Text,
    Type,
    Origin,
    Tool,
    Assessment,
}

/// <summary>Judul kelompok di daftar temuan (pengelompokan).</summary>
public sealed record FindingGroupRowViewModel(string Key, string Label, int Count)
{
    public string Text => $"{Label} · {Count}";
}

public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public static class Choices
{
    public static IReadOnlyList<Choice<Domain.Findings.FindingType?>> Types { get; } =
    [
        new(null, "All types"),
        new(Domain.Findings.FindingType.Code, "Code (static)"),
        new(Domain.Findings.FindingType.Web, "Web/API (dynamic)"),
        new(Domain.Findings.FindingType.Dependency, "Dependencies"),
        new(Domain.Findings.FindingType.Configuration, "Configuration"),
        new(Domain.Findings.FindingType.DesktopArtifact, "Desktop artifact"),
    ];

    public static IReadOnlyList<Choice<FindingOrigin>> Origins { get; } =
    [
        new(FindingOrigin.All, "All origins"),
        new(FindingOrigin.ScannerReported, "Tool result, undecided"),
        new(FindingOrigin.HumanValidated, "Validated by analyst"),
    ];

    public static IReadOnlyList<Choice<FindingSort>> Sorts { get; } =
    [
        new(FindingSort.SeverityDesc, "Highest severity"),
        new(FindingSort.DetectedNewest, "Most recently detected"),
        new(FindingSort.DetectedOldest, "Oldest detected"),
        new(FindingSort.TitleAsc, "Title A–Z"),
        new(FindingSort.ValidationStatus, "Validation status"),
    ];

    public static IReadOnlyList<Choice<FindingGrouping>> Groupings { get; } =
    [
        new(FindingGrouping.None, "No grouping"),
        new(FindingGrouping.Severity, "Group by: severity"),
        new(FindingGrouping.Type, "Group by: type"),
        new(FindingGrouping.Validation, "Group by: validation status"),
        new(FindingGrouping.Tool, "Group by: tool"),
        new(FindingGrouping.Asset, "Group by: asset"),
        new(FindingGrouping.Cwe, "Group by: CWE"),
    ];
}

public sealed record FilterChip(FilterKind Kind, string Label);
