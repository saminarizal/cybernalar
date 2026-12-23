using CyberNalar.Application.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Desktop.Hosting;

/// <summary>
/// <c>--check-engine</c>: tanpa membuka jendela, menjalankan engine lokal lewat host yang sama dengan aplikasi,
/// memanggil <c>/v1/health</c>, lalu menghentikannya. Dipakai untuk memverifikasi paket rilis yang sudah terpasang
/// dan oleh pengguna untuk diagnosis. Kode keluar: 0 sehat, 2 engine tidak ditemukan, 1 gagal.
/// </summary>
internal static class EngineCheck
{
    public static async Task<int> RunAsync(LaunchOptions launch)
    {
        await using var services = AppHost.Build(launch.ConfigurationOverrides);
        var host = services.GetRequiredService<IEngineHost>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            var handshake = await host.StartAsync(timeout.Token).ConfigureAwait(false);
            var health = await services.GetRequiredService<IEngineClient>().GetHealthAsync(timeout.Token).ConfigureAwait(false);
            Console.WriteLine($"engine-check: ok status={health.Status} version={health.Version} api={health.Api} port={handshake.Port}");
            await host.StopAsync(timeout.Token).ConfigureAwait(false);
            return health.Status == "ok" ? 0 : 1;
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException or HttpRequestException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            var code = host.State == EngineState.NotConfigured ? 2 : 1;
            Console.WriteLine($"engine-check: failed state={host.State} error={ex.GetType().Name} {host.LastError}");
            return code;
        }
    }
}
