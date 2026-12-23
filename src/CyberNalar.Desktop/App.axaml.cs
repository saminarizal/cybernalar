using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CyberNalar.Desktop.Hosting;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.Theming;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.Views;
using CyberNalar.Infrastructure.Paths;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Desktop;

public sealed partial class App : Avalonia.Application
{
    private ServiceProvider? _services;

    /// <summary>Opsi peluncuran dari <see cref="Program"/> (mis. --smoke-test). Diisi sebelum aplikasi dibuat.</summary>
    internal static LaunchOptions Launch { get; set; } = new();

    public IServiceProvider Services => _services ?? throw new InvalidOperationException("Services have not been built.");

    /// <summary>English interface: dates and numbers are formatted as en-US on every OS.</summary>
    public static void UseEnglishCulture()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    public override void Initialize()
    {
        UseEnglishCulture();
        AvaloniaXamlLoader.Load(this);
        FluentBridge.Apply(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _services = AppHost.Build(Launch.ConfigurationOverrides);
            var paths = _services.GetRequiredService<AppPaths>();
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    CrashReporter.Write(ex, paths.LogsDirectory, paths.DataRoot);
                }
            };
            var errors = _services.GetRequiredService<UiErrorHandler>();
            var notifications = _services.GetRequiredService<NotificationService>();
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                errors.ReportUnhandled(e.Exception);
                notifications.Error("An unexpected error occurred. Details are recorded in the application log.");
                e.Handled = !Launch.SmokeTest;
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                errors.ReportUnhandled(e.Exception);
                e.SetObserved();
            };

            var root = _services.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = root };
            _services.GetRequiredService<FilePickerService>().Attach(window);
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) => _services.Dispose();
            window.Opened += async (_, _) =>
            {
                await root.StartAsync().ConfigureAwait(true);
                if (Launch.SmokeTest)
                {
                    SmokeTest.Complete(desktop, root);
                }
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
