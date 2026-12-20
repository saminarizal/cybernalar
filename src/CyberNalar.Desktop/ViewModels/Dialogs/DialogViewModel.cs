using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CyberNalar.Desktop.ViewModels.Dialogs;

/// <summary>Dasar dialog modal. Hasil true = dikonfirmasi; dialog form menutup sendiri setelah simpan berhasil.</summary>
public abstract partial class DialogViewModel : ViewModelBase
{
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _isBusy;

    public abstract string Title { get; }

    public virtual string ConfirmText => "Simpan";

    public virtual string CancelText => "Batal";

    public virtual bool IsDestructive => false;

    public Task<bool> Result => _result.Task;

    public event EventHandler? Closed;

    public void Complete(bool confirmed)
    {
        if (_result.TrySetResult(confirmed))
        {
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void Cancel() => Complete(false);

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        Error = null;
        IsBusy = true;
        try
        {
            if (await OnConfirmAsync().ConfigureAwait(true))
            {
                Complete(true);
            }
        }
        catch (Exception ex) when (Services.UiErrorHandler.IsExpected(ex))
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Kembalikan false untuk tetap membuka dialog (mis. validasi gagal; set <see cref="Error"/>).</summary>
    protected virtual Task<bool> OnConfirmAsync() => Task.FromResult(true);
}

public sealed class ConfirmDialogViewModel(string title, string message, string confirmText, bool destructive) : DialogViewModel
{
    public override string Title { get; } = title;
    public string Message { get; } = message;
    public override string ConfirmText { get; } = confirmText;
    public override bool IsDestructive { get; } = destructive;
}

/// <summary>Meminta frasa sandi cadangan. Nilainya hanya disimpan di memori selama operasi.</summary>
public sealed partial class PassphraseDialogViewModel(string title, string message, bool requireConfirmation, bool optional) : DialogViewModel
{
    [ObservableProperty]
    private string _passphrase = string.Empty;

    [ObservableProperty]
    private string _confirmation = string.Empty;

    public override string Title { get; } = title;
    public string Message { get; } = message;
    public bool RequireConfirmation { get; } = requireConfirmation;
    public bool IsOptional { get; } = optional;
    public override string ConfirmText => "Lanjutkan";

    protected override Task<bool> OnConfirmAsync()
    {
        if (string.IsNullOrEmpty(Passphrase) && IsOptional)
        {
            return Task.FromResult(true);
        }
        if (Passphrase.Length < 12)
        {
            Error = "Frasa sandi minimal 12 karakter.";
            return Task.FromResult(false);
        }
        if (RequireConfirmation && Passphrase != Confirmation)
        {
            Error = "Konfirmasi frasa sandi tidak sama.";
            return Task.FromResult(false);
        }
        return Task.FromResult(true);
    }
}
