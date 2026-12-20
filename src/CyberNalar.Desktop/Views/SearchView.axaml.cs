using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using CyberNalar.Desktop.ViewModels;

namespace CyberNalar.Desktop.Views;

public sealed partial class SearchView : UserControl
{
    public SearchView()
    {
        InitializeComponent();
        QueryBox.AddHandler(KeyDownEvent, OnQueryKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>Fokus ke kotak pencarian setiap kali palet dibuka.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is SearchViewModel vm)
        {
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(SearchViewModel.IsOpen) && vm.IsOpen)
                {
                    Dispatcher.UIThread.Post(() => QueryBox.Focus(), DispatcherPriority.Input);
                }
            };
            if (vm.IsOpen)
            {
                Dispatcher.UIThread.Post(() => QueryBox.Focus(), DispatcherPriority.Input);
            }
        }
    }

    private void OnQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not SearchViewModel vm)
        {
            return;
        }
        var count = vm.Results.Count;
        var index = vm.Selected is null ? -1 : vm.Results.IndexOf(vm.Selected);
        switch (e.Key)
        {
            case Key.Down when count > 0:
                vm.Selected = vm.Results[Math.Min(count - 1, index + 1)];
                e.Handled = true;
                break;
            case Key.Up when count > 0:
                vm.Selected = vm.Results[Math.Max(0, index - 1)];
                e.Handled = true;
                break;
            case Key.Enter:
                vm.OpenResultCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void OnResultActivated(object? sender, TappedEventArgs e)
    {
        if (DataContext is SearchViewModel vm)
        {
            vm.OpenResultCommand.Execute(null);
        }
    }
}
