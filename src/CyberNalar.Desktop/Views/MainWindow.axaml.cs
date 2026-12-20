using Avalonia.Controls;
using Avalonia.Input;
using CyberNalar.Desktop.ViewModels;

namespace CyberNalar.Desktop.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>Pintasan global: Ctrl+K membuka pencarian, Esc menutup lapisan teratas.</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel root)
        {
            return;
        }
        if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control) && root.Content is ShellViewModel shell && root.Dialogs.Current is null)
        {
            shell.Search.Open();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (root.Dialogs.Current is { } dialog)
            {
                dialog.Complete(false);
                e.Handled = true;
            }
            else if (root.Content is ShellViewModel { Search.IsOpen: true } s)
            {
                s.Search.IsOpen = false;
                e.Handled = true;
            }
            else if (root.Content is ShellViewModel { Drawer.Current: not null } d)
            {
                d.Drawer.Close();
                e.Handled = true;
            }
        }
    }
}
