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
    private string _status = "Preparing the application";

    public string Version { get; } = $"Version {typeof(SplashViewModel).Assembly.GetName().Version?.ToString(3)} · All data is processed on this device";

    public async Task RunAsync()
    {
        theme.ApplySaved();
        if (engine.State == EngineState.Stopped)
        {
            _ = StartEngineAsync();
        }
        Status = "Opening workspace";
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
            Status = "The last workspace cannot be opened";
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The last workspace failed to open")]
    private partial void LogOpenFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The local engine failed to start")]
    private partial void LogEngineFailed(Exception ex);
}
