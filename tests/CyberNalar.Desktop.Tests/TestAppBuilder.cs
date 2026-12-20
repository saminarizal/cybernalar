using Avalonia;
using Avalonia.Headless;
using CyberNalar.Desktop;
using CyberNalar.Desktop.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace CyberNalar.Desktop.Tests;

/// <summary>Aplikasi CyberNalar yang sama, dirender dengan Skia di platform headless.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
