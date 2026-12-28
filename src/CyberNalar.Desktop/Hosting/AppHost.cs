using CyberNalar.Application;
using CyberNalar.Application.Engine;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.ViewModels.Pages;
using CyberNalar.Infrastructure;
using CyberNalar.Infrastructure.Paths;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace CyberNalar.Desktop.Hosting;

/// <summary>Composition root: konfigurasi, logging terstruktur, dan registrasi dependensi.</summary>
public static class AppHost
{
    public static ServiceProvider Build(IReadOnlyDictionary<string, string?>? overrides = null)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables("CYBERNALAR_")
            .AddInMemoryCollection(overrides ?? new Dictionary<string, string?>())
            .Build();
        var options = configuration.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();
        var paths = new AppPaths(string.IsNullOrWhiteSpace(options.DataRoot) ? Environment.GetEnvironmentVariable("CYBERNALAR_DATA_ROOT") : options.DataRoot);
        paths.EnsureCreated();

        var serilog = new LoggerConfiguration()
            .MinimumLevel.Is(Enum.TryParse<LogEventLevel>(options.Logging.MinimumLevel, true, out var level) ? level : LogEventLevel.Information)
            .Enrich.FromLogContext()
            .WriteTo.File(new CompactJsonFormatter(), Path.Combine(paths.LogsDirectory, "cybernalar-.clef"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: options.Logging.RetainedFileCount)
            .CreateLogger();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(options);
        services.AddLogging(b => b.ClearProviders().AddSerilog(serilog, dispose: true));
        services.AddCyberNalarInfrastructure(paths, () => ResolveEngine(options, paths));
        services.AddCyberNalarApplication();
        AddPresentation(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static void AddPresentation(IServiceCollection services)
    {
        services.AddSingleton<ThemeService>();
        services.AddSingleton<NotificationService>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<DrawerService>();
        services.AddSingleton<FilePickerService>();
        services.AddSingleton<UiErrorHandler>();
        services.AddSingleton<ImportCoordinator>();
        services.AddSingleton<ScanCoordinator>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<NavigationService>());
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<SearchViewModel>();
        services.AddTransient<ScanPanelViewModel>();
        foreach (var page in PageCatalog.PageTypes)
        {
            services.AddTransient(page);
        }
    }

    private static EngineLaunchOptions? ResolveEngine(AppOptions options, AppPaths paths)
    {
        var python = string.IsNullOrWhiteSpace(options.Engine.PythonPath) ? Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_PYTHON") : options.Engine.PythonPath;
        var dir = string.IsNullOrWhiteSpace(options.Engine.EngineDirectory) ? Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_DIR") : options.Engine.EngineDirectory;
        if (!string.IsNullOrWhiteSpace(python) && !string.IsNullOrWhiteSpace(dir) && File.Exists(python) && Directory.Exists(dir))
        {
            return new EngineLaunchOptions(python, ["-m", "app.main", "--log-level", "info"], dir, Path.Combine(paths.DataRoot, "engine"));
        }
        // Paket rilis: engine dibundel di samping aplikasi. Konfigurasi eksplisit (di atas) tetap didahulukan.
        return BundledEngine.Locate(AppContext.BaseDirectory) is { } bundled
            ? new EngineLaunchOptions(bundled.Python, BundledEngine.Arguments, bundled.Directory, Path.Combine(paths.DataRoot, "engine"))
            : null;
    }
}
