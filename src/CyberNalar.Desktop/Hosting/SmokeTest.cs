using Avalonia.Controls.ApplicationLifetimes;
using CyberNalar.Desktop.ViewModels;

namespace CyberNalar.Desktop.Hosting;

/// <summary>Keluar setelah layar pertama tampil; mencetak layar tersebut ke stdout untuk log CI.</summary>
internal static class SmokeTest
{
    public static void Complete(IClassicDesktopStyleApplicationLifetime desktop, MainWindowViewModel root)
    {
        var screen = root.Content?.GetType().Name ?? "(kosong)";
        Console.WriteLine($"smoke-test: layar pertama = {screen}");
        desktop.Shutdown(root.Content is null or SplashViewModel ? 1 : 0);
    }
}
