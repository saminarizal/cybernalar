using CyberNalar.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Desktop.Services;

public interface INavigationService
{
    PageViewModel? Current { get; }

    bool CanGoBack { get; }

    event EventHandler<PageViewModel>? Navigated;

    /// <summary>Halaman selesai dimuat (judul dan data sudah tersedia).</summary>
    event EventHandler<PageViewModel>? Loaded;

    Task NavigateAsync<TPage>(object? parameter = null) where TPage : PageViewModel;

    Task NavigateAsync(Type pageType, object? parameter = null);

    Task GoBackAsync();

    Task ReloadAsync();
}

/// <summary>Navigasi berbasis ViewModel di dalam shell. Halaman dibuat lewat DI dan dimuat lewat <see cref="PageViewModel.LoadAsync"/>.</summary>
public sealed class NavigationService(IServiceProvider services) : INavigationService
{
    private const int MaxHistory = 30;
    private readonly List<(Type Type, object? Parameter)> _history = [];
    private (Type Type, object? Parameter)? _currentEntry;

    public PageViewModel? Current { get; private set; }

    public bool CanGoBack => _history.Count > 0;

    public event EventHandler<PageViewModel>? Navigated;

    public event EventHandler<PageViewModel>? Loaded;

    public Task NavigateAsync<TPage>(object? parameter = null) where TPage : PageViewModel => NavigateAsync(typeof(TPage), parameter);

    public async Task NavigateAsync(Type pageType, object? parameter = null)
    {
        ArgumentNullException.ThrowIfNull(pageType);
        if (_currentEntry is { } entry)
        {
            _history.Add(entry);
            if (_history.Count > MaxHistory)
            {
                _history.RemoveAt(0);
            }
        }
        await ShowAsync(pageType, parameter).ConfigureAwait(true);
    }

    public async Task GoBackAsync()
    {
        if (_history.Count == 0)
        {
            return;
        }
        var previous = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        await ShowAsync(previous.Type, previous.Parameter).ConfigureAwait(true);
    }

    public Task ReloadAsync() => Current is null ? Task.CompletedTask : Current.LoadAsync(_currentEntry?.Parameter);

    /// <summary>Mengosongkan riwayat saat workspace berganti.</summary>
    public void Reset()
    {
        _history.Clear();
        _currentEntry = null;
        Current = null;
    }

    private async Task ShowAsync(Type pageType, object? parameter)
    {
        var page = (PageViewModel)services.GetRequiredService(pageType);
        (Current as IDisposable)?.Dispose();
        Current = page;
        _currentEntry = (pageType, parameter);
        Navigated?.Invoke(this, page);
        try
        {
            await page.LoadAsync(parameter).ConfigureAwait(true);
        }
        catch (Exception ex) when (UiErrorHandler.IsExpected(ex))
        {
            services.GetRequiredService<NotificationService>().Error(ex.Message);
        }
        if (ReferenceEquals(Current, page))
        {
            Loaded?.Invoke(this, page);
        }
    }
}
