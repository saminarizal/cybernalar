using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using CyberNalar.Desktop.Hosting;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels;
using CyberNalar.Desktop.Views;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Desktop.Tests;

/// <summary>
/// Satu sesi aplikasi: komposisi DI yang sama dengan aplikasi (AppHost), jendela utama sungguhan,
/// dan folder data sementara. Dipakai untuk uji alur dan tangkapan layar.
/// </summary>
public sealed class UiSession : IAsyncDisposable
{
    private UiSession(string dataRoot)
    {
        DataRoot = dataRoot;
        Services = AppHost.Build(new Dictionary<string, string?> { ["CyberNalar:DataRoot"] = dataRoot });
        Root = Services.GetRequiredService<MainWindowViewModel>();
        Window = new MainWindow { DataContext = Root, Width = 1440, Height = 900 };
        Services.GetRequiredService<FilePickerService>().Attach(Window);
        Window.Show();
    }

    public string DataRoot { get; }

    public ServiceProvider Services { get; }

    public MainWindowViewModel Root { get; }

    public MainWindow Window { get; }

    public string WorkspaceRoot => Path.Combine(DataRoot, "workspaces", "uji");

    public ShellViewModel Shell => Root.Content as ShellViewModel ?? throw new InvalidOperationException($"Layar saat ini {Root.Content?.GetType().Name}, bukan shell.");

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    public static async Task<UiSession> StartAsync(string? dataRoot = null)
    {
        var session = new UiSession(dataRoot ?? Path.Combine(Path.GetTempPath(), "cybernalar-ui-" + Guid.NewGuid().ToString("N")));
        await session.Root.StartAsync();
        session.Pump();
        return session;
    }

    /// <summary>Menjalankan antrean dispatcher dan satu frame render.</summary>
    public void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Menunggu kondisi UI (mis. dialog berikutnya muncul) sambil menjalankan dispatcher; gagal setelah 5 detik.</summary>
    public async Task WaitForAsync(Func<bool> condition, string description)
    {
        for (var i = 0; i < 250; i++)
        {
            Pump();
            if (condition())
            {
                return;
            }
            await Task.Delay(20);
        }
        Assert.Fail("Menunggu terlalu lama: " + description);
    }

    /// <summary>Membuat workspace lewat layar penyiapan, seperti pengguna.</summary>
    public async Task CreateWorkspaceThroughUiAsync()
    {
        Root.ShowWorkspaceSetup();
        var setup = Assert.IsType<WorkspaceSetupViewModel>(Root.Content);
        setup.Name = "Demo";
        setup.Location = WorkspaceRoot;
        setup.Confirmed = true;
        await setup.CreateCommand.ExecuteAsync(null);
        Pump();
    }

    public void Resize(double width, double height)
    {
        Window.Width = width;
        Window.Height = height;
        Pump();
    }

    /// <summary>Menyimpan frame yang dirender ke folder artefak CI (CYBERNALAR_SCREENSHOT_DIR) atau folder keluaran uji.</summary>
    public string Capture(string name)
    {
        Pump();
        var directory = Environment.GetEnvironmentVariable("CYBERNALAR_SCREENSHOT_DIR") is { Length: > 0 } dir
            ? dir
            : Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name + ".png");
        using var frame = Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Frame tidak dirender.");
        Assert.Equal((int)Window.Width, frame.PixelSize.Width);
        Assert.Equal((int)Window.Height, frame.PixelSize.Height);
        frame.Save(path);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        Window.Close();
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
    }

    public void DeleteData()
    {
        try
        {
            Directory.Delete(DataRoot, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
