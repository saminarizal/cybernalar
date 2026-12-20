using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using Microsoft.Extensions.Logging;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>
/// Splash: menerapkan tema, membuka workspace terakhir bila ada, dan menyalakan engine lokal bila
/// dikonfigurasi (tidak memblokir; status engine tampil di sidebar).
/// </summary>
public sealed partial class SplashViewModel(
    MainWindowViewModel root,
    ThemeService theme,
    WorkspaceSetupService workspaces,
    IEngineHost engine,
    ILogger<SplashViewModel> logger) : ViewModelBase
{
    [ObservableProperty]
    private string _status = "Menyiapkan aplikasi";

    public string Version { get; } = $"Versi {typeof(SplashViewModel).Assembly.GetName().Version?.ToString(3)} · Semua data diproses di perangkat ini";

    public async Task RunAsync()
    {
        theme.ApplySaved();
        if (engine.State == EngineState.Stopped)
        {
            _ = StartEngineAsync();
        }
        Status = "Membuka workspace";
        try
        {
            if (await workspaces.TryOpenLastAsync().ConfigureAwait(true) is not null)
            {
                await root.ShowShellAsync().ConfigureAwait(true);
                return;
            }
        }
#pragma warning disable CA1031 // Workspace rusak tidak boleh menghentikan aplikasi; pengguna diarahkan ke layar sambutan.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogOpenFailed(ex);
            Status = "Workspace terakhir tidak dapat dibuka";
        }
        root.ShowWelcome();
    }

    private async Task StartEngineAsync()
    {
        try
        {
            await engine.StartAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException or FormatException or System.ComponentModel.Win32Exception)
        {
            LogEngineFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace terakhir gagal dibuka")]
    private partial void LogOpenFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Engine lokal gagal dijalankan")]
    private partial void LogEngineFailed(Exception ex);
}
