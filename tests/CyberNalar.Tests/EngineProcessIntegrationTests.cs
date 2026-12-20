using CyberNalar.Application.Engine;
using CyberNalar.Infrastructure.Engine;

namespace CyberNalar.Tests;

/// <summary>
/// Integrasi lintas bahasa : .NET menjalankan engine Python sungguhan.
/// Dijalankan bila CYBERNALAR_ENGINE_PYTHON dan CYBERNALAR_ENGINE_DIR di-set (CI & spike T470);
/// selain itu di-skip — tidak pernah dianggap lulus dengan mock.
/// </summary>
public class EngineProcessIntegrationTests
{
    private static EngineLaunchOptions? OptionsFromEnvironment()
    {
        var python = Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_PYTHON");
        var dir = Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_DIR");
        if (string.IsNullOrWhiteSpace(python) || string.IsNullOrWhiteSpace(dir))
        {
            return null;
        }
        var data = Path.Combine(Path.GetTempPath(), "cybernalar-it-" + Guid.NewGuid().ToString("N"));
        return new EngineLaunchOptions(python, ["-m", "app.main", "--log-level", "warning"], dir, data);
    }

    [Fact]
    public async Task Start_handshake_health_and_stop()
    {
        var options = OptionsFromEnvironment();
        Assert.SkipWhen(options is null, "CYBERNALAR_ENGINE_PYTHON / CYBERNALAR_ENGINE_DIR not set");

        await using var host = new EngineProcessManager(() => options);
        using var client = new EngineHttpClient(host);

        var hs = await host.StartAsync();
        Assert.Equal(EngineState.Running, host.State);
        Assert.Equal("v1", hs.Api);

        var health = await client.GetHealthAsync();
        Assert.Equal("ok", health.Status);

        var hw = await client.GetHardwareAsync();
        Assert.True(hw.RamTotalMb > 0);

        var ps = await client.GetProcessStatsAsync();
        Assert.True(ps.RssMb > 0);
        Assert.True(ps.Threads >= 1);

        // Modul yang belum dibangun dilaporkan "planned", tidak dipalsukan (ADR-0019 menambah impor dan korelasi).
        var caps = await client.GetCapabilitiesAsync();
        string[] available = ["engine.core", "import.sarif", "import.tools", "correlate", "tools.detect", "validation", "prioritize", "ai.providers", "ai.analysis", "kb.rag", "lab"];
        Assert.Equal(available.Order(), caps.Capabilities.Where(c => c.IsAvailable).Select(c => c.Id).Order());
        Assert.Contains(caps.Capabilities, c => c.Id == "hypothesis.xaivd" && !c.IsAvailable);

        await host.StopAsync();
        Assert.Equal(EngineState.Stopped, host.State);
        Assert.Null(host.Connection);
    }

    [Fact]
    public async Task Request_without_token_is_rejected()
    {
        var options = OptionsFromEnvironment();
        Assert.SkipWhen(options is null, "CYBERNALAR_ENGINE_PYTHON / CYBERNALAR_ENGINE_DIR not set");

        await using var host = new EngineProcessManager(() => options);
        var hs = await host.StartAsync();
        using var anon = new HttpClient { BaseAddress = hs.BaseAddress };
        using var resp = await anon.GetAsync(new Uri("v1/health", UriKind.Relative));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Unconfigured_engine_reports_not_configured()
    {
        await using var host = new EngineProcessManager(() => null);
        Assert.Equal(EngineState.NotConfigured, host.State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());
    }
}
