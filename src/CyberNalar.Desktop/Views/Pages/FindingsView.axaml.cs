using Avalonia.Controls;
using Avalonia.Input;
using CyberNalar.Desktop.ViewModels.Pages;

namespace CyberNalar.Desktop.Views.Pages;

public sealed partial class FindingsView : UserControl
{
    public FindingsView() => InitializeComponent();

    private void OnRowActivated(object? sender, TappedEventArgs e) => (DataContext as FindingsViewModel)?.OpenCommand.Execute(null);

    private void OnRowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is FindingsViewModel vm)
        {
            vm.OpenCommand.Execute(null);
            e.Handled = true;
        }
    }
}
