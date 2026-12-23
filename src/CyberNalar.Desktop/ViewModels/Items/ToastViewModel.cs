using CommunityToolkit.Mvvm.Input;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels;

public sealed partial class ToastViewModel(ToastTone tone, string message, DateTimeOffset at, Action<ToastViewModel> dismiss) : ViewModelBase
{
    public ToastTone Tone { get; } = tone;
    public string Message { get; } = message;
    public string Time { get; } = at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    public bool IsSuccess => Tone == ToastTone.Success;
    public bool IsError => Tone == ToastTone.Error;
    public bool IsWarning => Tone == ToastTone.Warning;
    public bool IsInfo => Tone == ToastTone.Info;
    public string IconKind => Tone switch { ToastTone.Success => "check-circle", ToastTone.Warning => "alert-triangle", ToastTone.Error => "alert-triangle", _ => "info" };

    [RelayCommand]
    private void Dismiss() => dismiss(this);
}
