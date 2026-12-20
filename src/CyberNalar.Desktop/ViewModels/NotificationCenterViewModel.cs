using CommunityToolkit.Mvvm.Input;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Drawer riwayat notifikasi sesi ini (tidak disimpan ke disk).</summary>
public sealed partial class NotificationCenterViewModel(NotificationService notifications, DrawerService drawer) : ViewModelBase
{
    public NotificationService Notifications { get; } = notifications;

    public bool IsEmpty => Notifications.History.Count == 0;

    [RelayCommand]
    private void Close() => drawer.Close();
}
