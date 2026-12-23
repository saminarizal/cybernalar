using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Pages;

namespace CyberNalar.Desktop.ViewModels;

public sealed record SearchItemViewModel(SearchResult Result)
{
    public string Title => Result.Title;
    public string Subtitle => Result.Subtitle;
    public string Kind => Result.Kind switch
    {
        SearchResultKind.Project => "Projects",
        SearchResultKind.Asset => "Asset",
        SearchResultKind.Assessment => "Assessment",
        _ => "Findings",
    };
    public string Icon => Result.Kind switch
    {
        SearchResultKind.Project => "folder",
        SearchResultKind.Asset => "cpu",
        SearchResultKind.Assessment => "layers",
        _ => "list",
    };
}

/// <summary>Pencarian global (Ctrl+K): proyek, aset, asesmen, dan temuan di workspace aktif.</summary>
public sealed partial class SearchViewModel(ISearchQueries search, NavigationService navigation, UiErrorHandler errors) : ViewModelBase, IDisposable
{
    private CancellationTokenSource? _pending;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private SearchItemViewModel? _selected;

    [ObservableProperty]
    private bool _hasSearched;

    public ObservableCollection<SearchItemViewModel> Results { get; } = [];

    public bool ShowEmpty => HasSearched && Results.Count == 0;

    public void Dispose()
    {
        _pending?.Cancel();
        _pending?.Dispose();
    }

    public void Open()
    {
        Query = string.Empty;
        Results.Clear();
        HasSearched = false;
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    partial void OnQueryChanged(string value) => _ = RunSearchAsync(value);

    private async Task RunSearchAsync(string text)
    {
        _pending?.Cancel();
        _pending?.Dispose();
        var cts = _pending = new CancellationTokenSource();
        try
        {
            await Task.Delay(150, cts.Token).ConfigureAwait(true);
            var found = await search.SearchAsync(text, 30, cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested)
            {
                return;
            }
            Results.Clear();
            foreach (var r in found)
            {
                Results.Add(new SearchItemViewModel(r));
            }
            HasSearched = text.Trim().Length >= 2;
            Selected = Results.FirstOrDefault();
            OnPropertyChanged(nameof(ShowEmpty));
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private async Task OpenResultAsync(SearchItemViewModel? item)
    {
        item ??= Selected;
        if (item is null)
        {
            return;
        }
        IsOpen = false;
        await errors.RunAsync(() => item.Result.Kind switch
        {
            SearchResultKind.Finding => navigation.NavigateAsync<FindingDetailViewModel>(item.Result.Id),
            SearchResultKind.Assessment => navigation.NavigateAsync<AssessmentHistoryViewModel>(item.Result.ProjectId),
            _ => navigation.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(item.Result.ProjectId ?? item.Result.Id, item.Result.Kind == SearchResultKind.Asset ? ProjectTab.Assets : ProjectTab.Overview)),
        }).ConfigureAwait(true);
    }
}
