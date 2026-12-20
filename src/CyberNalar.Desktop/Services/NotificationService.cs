using System.Collections.ObjectModel;
using Avalonia.Threading;
using CyberNalar.Desktop.ViewModels;

namespace CyberNalar.Desktop.Services;

public enum ToastTone
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>Toast di pojok kanan bawah dan riwayat singkat untuk pusat notifikasi.</summary>
public sealed class NotificationService
{
    private const int HistoryLimit = 30;

    public ObservableCollection<ToastViewModel> Toasts { get; } = [];

    public ObservableCollection<ToastViewModel> History { get; } = [];

    public TimeSpan AutoDismiss { get; set; } = TimeSpan.FromSeconds(6);

    public void Show(ToastTone tone, string message)
    {
        var toast = new ToastViewModel(tone, message, DateTimeOffset.Now, Dismiss);
        Toasts.Add(toast);
        History.Insert(0, toast);
        while (History.Count > HistoryLimit)
        {
            History.RemoveAt(History.Count - 1);
        }
        if (AutoDismiss > TimeSpan.Zero)
        {
            DispatcherTimer.RunOnce(() => Dismiss(toast), AutoDismiss);
        }
    }

    public void Success(string message) => Show(ToastTone.Success, message);

    public void Error(string message) => Show(ToastTone.Error, message);

    public void Dismiss(ToastViewModel toast) => Toasts.Remove(toast);
}
