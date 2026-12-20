using Avalonia.Controls;
using Avalonia.Input;
using CyberNalar.Desktop.ViewModels;

namespace CyberNalar.Desktop.Views;

public sealed partial class ShellView : UserControl
{
    public ShellView() => InitializeComponent();

    /// <summary>Memilih proyek di pengalih menutup flyout; navigasi dijalankan ViewModel.</summary>
    private void OnProjectChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0)
        {
            ProjectSwitcher.Flyout?.Hide();
        }
    }

    /// <summary>Klik di luar palet perintah menutupnya.</summary>
    private void OnOverlayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && DataContext is ShellViewModel shell)
        {
            shell.Search.IsOpen = false;
        }
    }
}
