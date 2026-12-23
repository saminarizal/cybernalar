using Avalonia;
using CyberNalar.Desktop.Hosting;

namespace CyberNalar.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        App.Launch = LaunchOptions.Parse(args);
        App.UseIndonesianCulture();
        if (App.Launch.CheckEngine)
        {
            return EngineCheck.RunAsync(App.Launch).GetAwaiter().GetResult();
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Dipakai juga oleh pratinjau desainer dan uji headless.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
