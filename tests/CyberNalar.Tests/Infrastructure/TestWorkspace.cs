using CyberNalar.Application;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Services;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Projects;
using CyberNalar.Infrastructure;
using CyberNalar.Infrastructure.Paths;
using CyberNalar.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Komposisi Infrastructure + Application yang sama dengan aplikasi, di atas folder data sementara.
/// Basis data SQLite sungguhan; tidak ada mock repositori.
/// </summary>
public sealed class TestWorkspace : IAsyncDisposable
{
    private readonly Action<IServiceCollection>? _configure;

    private TestWorkspace(string dataRoot, ServiceProvider services, Action<IServiceCollection>? configure)
    {
        DataRoot = dataRoot;
        Services = services;
        _configure = configure;
    }

    public string DataRoot { get; }

    public string WorkspaceRoot => Path.Combine(DataRoot, "workspaces", "uji");

    public ServiceProvider Services { get; private set; }

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    /// <param name="configure">Mengganti layanan setelah komposisi standar (mis. engine pemutar ulang hasil nyata).</param>
    public static async Task<TestWorkspace> CreateAsync(bool createWorkspace = true, string? dataRoot = null, Action<IServiceCollection>? configure = null)
    {
        dataRoot ??= Path.Combine(Path.GetTempPath(), "cybernalar-test-" + Guid.NewGuid().ToString("N"));
        var ws = new TestWorkspace(dataRoot, Build(dataRoot, configure), configure);
        if (createWorkspace)
        {
            await ws.Get<WorkspaceSetupService>().CreateAsync(new CreateWorkspaceCommand("Demo", ws.WorkspaceRoot, true, 365, true));
        }
        return ws;
    }

    /// <summary>Menutup semua layanan lalu membangun ulang komposisi di folder data yang sama (simulasi aplikasi dibuka ulang).</summary>
    public async Task RestartAsync()
    {
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Services = Build(DataRoot, _configure);
    }

    public async Task<Project> CreateProjectAsync(string name = "Portal Akademik", params AssessmentType[] types)
    {
        var today = Get<IClock>().Today;
        return await Get<ProjectService>().CreateAsync(new CreateProjectCommand(name, "Biro TI", null, "Kepala Biro TI", today.AddDays(-1), today.AddDays(30),
            types.Length == 0 ? [AssessmentType.Sast, AssessmentType.Sca] : types, null, true,
            new InitialAsset(AssetType.SourceRepository, "portal-akademik", "git.example.ac.id/biro-ti/portal-akademik")));
    }

    /// <summary>Koneksi langsung ke basis data workspace untuk menyiapkan atau memeriksa baris secara eksplisit.</summary>
    public Task<SqliteConnection> OpenRawAsync() => WorkspaceDatabase.OpenAsync(new WorkspaceLayout(WorkspaceRoot).DatabasePath);

    private static ServiceProvider Build(string dataRoot, Action<IServiceCollection>? configure)
    {
        var paths = new AppPaths(dataRoot);
        paths.EnsureCreated();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCyberNalarInfrastructure(paths, () => null);
        services.AddCyberNalarApplication();
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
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
