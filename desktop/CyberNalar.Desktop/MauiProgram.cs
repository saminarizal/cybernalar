using CyberNalar.Application.Engine;
using CyberNalar.Desktop.Services;
using CyberNalar.Infrastructure.Engine;
using Microsoft.Extensions.Logging;
using MudBlazor.Services;

namespace CyberNalar.Desktop;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddMudServices();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        var dataDir = AppPaths.DataDirectory;
        Directory.CreateDirectory(dataDir);

        builder.Services.AddSingleton<ISecretStore, MauiSecretStore>();
        builder.Services.AddSingleton<IEngineHost>(sp => new EngineProcessManager(
            () => EngineLaunchConfiguration.Resolve(dataDir),
            sp.GetRequiredService<ILogger<EngineProcessManager>>()));
        builder.Services.AddSingleton<IEngineClient, EngineHttpClient>();
        builder.Services.AddSingleton<UiPreferences>();

        return builder.Build();
    }
}
