using System.Text.Json.Nodes;

namespace CyberNalar.Application.Engine;

public enum EngineState
{
    NotConfigured,
    Stopped,
    Starting,
    Running,
    Failed,
}

/// <summary>Cara menjalankan proses AI Engine. Phase 1: dari variabel lingkungan; Phase 8: runtime terbundel.</summary>
public sealed record EngineLaunchOptions(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory, string DataDirectory)
{
    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>Port: siklus hidup proses engine lokal (ADR-0010).</summary>
public interface IEngineHost : IAsyncDisposable
{
    EngineState State { get; }
    string? LastError { get; }
    EngineHandshake? Connection { get; }
    event EventHandler? StateChanged;
    Task<EngineHandshake> StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}

/// <summary>Port: panggilan API engine.</summary>
public interface IEngineClient
{
    Task<EngineHealth> GetHealthAsync(CancellationToken cancellationToken = default);
    Task<EngineHardware> GetHardwareAsync(CancellationToken cancellationToken = default);
    Task<EngineProcessStats> GetProcessStatsAsync(CancellationToken cancellationToken = default);
    Task<EngineCapabilityList> GetCapabilitiesAsync(CancellationToken cancellationToken = default);

    /// <summary>PUT /v1/workspace: akar workspace aktif tempat engine boleh membaca berkas impor.</summary>
    Task SetWorkspaceAsync(string rootPath, CancellationToken cancellationToken = default);

    /// <summary>POST /v1/jobs. Mengirim ulang <c>job_id</c> yang sama bersifat idempoten.</summary>
    Task<EngineJobStatus> SubmitImportAsync(EngineImportJobRequest request, CancellationToken cancellationToken = default);

    Task<EngineJobStatus> GetJobAsync(string jobId, CancellationToken cancellationToken = default);

    Task<EngineJobStatus> CancelJobAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>GET /v1/tools. <paramref name="probeVersions"/> menjalankan <c>--version</c> alat yang terpasang.</summary>
    Task<ToolInventory> GetToolsAsync(bool probeVersions, CancellationToken cancellationToken = default);

    /// <summary>
    /// Panggilan JSON kontrak 1.2 (AI, basis pengetahuan, prioritas, job AI). <paramref name="providerCredential"/>
    /// dikirim hanya sebagai header X-CN-Provider-Credential dan tidak pernah dicatat.
    /// Problem engine dilempar sebagai <see cref="EngineProblemException"/>.
    /// </summary>
    Task<JsonNode> SendJsonAsync(HttpMethod method, string path, JsonNode? body, string? providerCredential = null, CancellationToken cancellationToken = default);
}

/// <summary>Port: penyimpanan rahasia OS (Windows Credential Locker / macOS Keychain).</summary>
public interface ISecretStore
{
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value);
    bool Remove(string key);
}
