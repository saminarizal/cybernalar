using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.ViewModels.Dialogs;

namespace CyberNalar.Desktop.Services;

/// <summary>Dialog modal di dalam jendela (overlay). Satu dialog aktif pada satu waktu.</summary>
public sealed partial class DialogService : ObservableObject
{
    [ObservableProperty]
    private DialogViewModel? _current;

    public Task<bool> ShowAsync(DialogViewModel dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        Current?.Complete(false);
        dialog.Closed += (_, _) =>
        {
            if (ReferenceEquals(Current, dialog))
            {
                Current = null;
            }
        };
        Current = dialog;
        return dialog.Result;
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive = false) =>
        ShowAsync(new ConfirmDialogViewModel(title, message, confirmText, destructive));
}

/// <summary>Panel samping kontekstual (drawer) di kanan.</summary>
public sealed partial class DrawerService : ObservableObject
{
    [ObservableProperty]
    private object? _current;

    public void Open(object content) => Current = content;

    public void Close() => Current = null;
}
