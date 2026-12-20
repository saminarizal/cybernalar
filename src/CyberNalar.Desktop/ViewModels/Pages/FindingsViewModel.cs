using System.Collections.ObjectModel;
// Beberapa nilai awal ditulis langsung ke field agar handler perubahan (kueri ulang) tidak terpicu saat pemuatan.
#pragma warning disable MVVMTK0034
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>
/// Daftar temuan dari basis data, dengan filter dan halaman. Temuan hanya berasal dari hasil alat yang diimpor;
/// importer belum tersedia pada fase ini sehingga daftar kosong menampilkan penjelasan, bukan data contoh.
/// </summary>
public sealed partial class FindingsViewModel(IFindingQueries findings, IProjectRepository projects, INavigationService navigation) : PageViewModel, IDisposable
{
    private const int PageSize = 50;
    private CancellationTokenSource? _pendingSearch;

    public override string Title => "Temuan";
    public override string NavKey => "findings";

    public ObservableCollection<FindingItemViewModel> Items { get; } = [];
    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public IReadOnlyList<SeverityFilterOption> SeverityOptions => SeverityFilterOption.All;
    public IReadOnlyList<ValidationFilterOption> ValidationOptions => ValidationFilterOption.All;

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] private SeverityFilterOption _selectedSeverity = SeverityFilterOption.All[0];
    [ObservableProperty] private ValidationFilterOption _selectedValidation = ValidationFilterOption.All[0];
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private int _total;
    [ObservableProperty] private int _offset;
    [ObservableProperty] private FindingItemViewModel? _selected;

    public ObservableCollection<FilterChip> ActiveFilters { get; } = [];

    public bool IsEmpty => !IsLoading && Items.Count == 0;

    public void Dispose()
    {
        _pendingSearch?.Cancel();
        _pendingSearch?.Dispose();
    }
    public bool HasFilters => SelectedProject?.Id is not null || SelectedSeverity.Value is not null || SelectedValidation.Value is not null || Search.Trim().Length > 0;
    public string RangeText => Total == 0 ? "0 temuan" : $"{Offset + 1}–{Offset + Items.Count} dari {Total} temuan";
    public bool CanPrevious => Offset > 0;
    public bool CanNext => Offset + Items.Count < Total;

    protected override async Task OnLoadAsync(object? parameter)
    {
        ProjectOptions.Clear();
        ProjectOptions.Add(ProjectFilterOption.AllProjects);
        foreach (var p in await projects.ListAsync(ProjectFilter.All).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        _selectedProject = ProjectOptions.FirstOrDefault(o => o.Id == parameter as string) ?? ProjectFilterOption.AllProjects;
        OnPropertyChanged(nameof(SelectedProject));
        await QueryAsync(0).ConfigureAwait(true);
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value) => _ = QueryAsync(0);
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
        var page = await findings.ListAsync(new FindingQuery
        {
            ProjectId = SelectedProject?.Id,
            Text = Search.Trim().Length > 0 ? Search.Trim() : null,
            Severities = SelectedSeverity.Value is { } s ? [s] : [],
            Validation = SelectedValidation.Value,
            Offset = offset,
            Limit = PageSize,
        }).ConfigureAwait(true);
        Items.Clear();
        foreach (var item in page.Items)
        {
            Items.Add(new FindingItemViewModel(item));
        }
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
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _selectedProject = ProjectFilterOption.AllProjects;
        _selectedSeverity = SeverityFilterOption.All[0];
        _selectedValidation = ValidationFilterOption.All[0];
        _search = string.Empty;
        OnPropertyChanged(string.Empty);
        _ = QueryAsync(0);
    }

    [RelayCommand]
    private Task PreviousAsync() => QueryAsync(Math.Max(0, Offset - PageSize));

    [RelayCommand]
    private Task NextAsync() => QueryAsync(Offset + PageSize);

    [RelayCommand]
    private Task OpenAsync(FindingItemViewModel? item)
    {
        item ??= Selected;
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
}

public sealed record FilterChip(FilterKind Kind, string Label);
