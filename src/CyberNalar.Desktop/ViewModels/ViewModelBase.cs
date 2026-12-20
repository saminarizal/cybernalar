using CommunityToolkit.Mvvm.ComponentModel;

namespace CyberNalar.Desktop.ViewModels;

public abstract class ViewModelBase : ObservableObject;

/// <summary>Halaman di dalam shell. <see cref="NavKey"/> menentukan item sidebar yang aktif.</summary>
public abstract partial class PageViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isLoading;

    public abstract string Title { get; }

    public abstract string NavKey { get; }

    public async Task LoadAsync(object? parameter)
    {
        IsLoading = true;
        try
        {
            await OnLoadAsync(parameter).ConfigureAwait(true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    protected abstract Task OnLoadAsync(object? parameter);
}
