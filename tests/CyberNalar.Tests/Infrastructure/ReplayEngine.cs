using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CyberNalar.Application.Engine;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Engine pengganti untuk uji integrasi .NET: memutar ulang keluaran <c>import.parse</c> NYATA yang direkam
/// dari engine Python (Fixtures/engine/*.result.json) berdasarkan SHA-256 berkas yang diimpor. Tidak membuat
/// hasil sendiri; berkas yang tidak terdaftar dijawab problem <c>unsupported_format</c> seperti engine asli.
/// </summary>
public sealed class ReplayEngine : IEngineHost, IEngineClient
{
    private readonly ConcurrentDictionary<string, string> _byHash = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (EngineImportJobRequest Request, int Polls)> _jobs = new(StringComparer.Ordinal);

    public static string FixtureDirectory => Path.Combine(AppContext.BaseDirectory, "Fixtures", "engine");

    public EngineState State => EngineState.Running;
    public string? LastError => null;
    public EngineHandshake? Connection { get; } = new(50123, new string('x', 43), "0.2.0-replay", "v1");
    public string? WorkspaceRoot { get; private set; }
    public List<string> Cancelled { get; } = [];

    /// <summary>Jumlah poll sebelum job selesai; uji pembatalan memakai nilai besar.</summary>
    public int PollsUntilDone { get; set; } = 2;

    public event EventHandler? StateChanged
    {
        add { }
        remove { }
    }

    /// <summary>Menulis berkas laporan uji dan mendaftarkan hasil rekamannya. Mengembalikan path berkas.</summary>
    public string Register(string recordedResult, string reportFile, string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, reportFile);
        // Isi berkas unik per pendaftaran agar hash berbeda, seperti dua laporan berbeda dari alat.
        File.WriteAllText(path, $"{{\"replay\":\"{recordedResult}\",\"nonce\":\"{Guid.NewGuid():N}\"}}");
        _byHash[Hash(path)] = Path.Combine(FixtureDirectory, recordedResult);
        return path;
    }

    /// <summary>Jawaban untuk panggilan JSON kontrak 1.2 (AI, prioritas, basis pengetahuan) yang disusun oleh uji.</summary>
    public Func<HttpMethod, string, JsonNode?, string?, JsonNode>? JsonResponder { get; set; }

    public List<(HttpMethod Method, string Path, JsonNode? Body, string? Credential)> JsonCalls { get; } = [];

    public Task<JsonNode> SendJsonAsync(HttpMethod method, string path, JsonNode? body, string? providerCredential = null, CancellationToken cancellationToken = default)
    {
        JsonCalls.Add((method, path, body?.DeepClone(), providerCredential));
        var responder = JsonResponder ?? throw new NotSupportedException($"Tidak ada jawaban uji untuk {method} {path}.");
        return Task.FromResult(responder(method, path, body, providerCredential));
    }

    public Task<EngineHandshake> StartAsync(CancellationToken cancellationToken = default) => Task.FromResult(Connection!);

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public Task SetWorkspaceAsync(string rootPath, CancellationToken cancellationToken = default)
    {
        WorkspaceRoot = rootPath;
        return Task.CompletedTask;
    }

    public Task<EngineJobStatus> SubmitImportAsync(EngineImportJobRequest request, CancellationToken cancellationToken = default)
    {
        _jobs.TryAdd(request.JobId, (request, 0));
        return Task.FromResult(new EngineJobStatus(EngineContract.Version, request.JobId, "queued", null, new EngineJobProgress(0, null), null, null, null));
    }

    public Task<EngineJobStatus> GetJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        var (request, polls) = _jobs[jobId];
        _jobs[jobId] = (request, polls + 1);
        if (polls + 1 < PollsUntilDone)
        {
            return Task.FromResult(new EngineJobStatus(EngineContract.Version, jobId, "running", "normalizing", new EngineJobProgress(polls, null), null, null, null));
        }
        var stored = Path.Combine(WorkspaceRoot ?? throw new InvalidOperationException("workspace belum ditetapkan"), request.Payload.SourcePath);
        if (Hash(stored) != request.Payload.Sha256)
        {
            return Task.FromResult(Failed(jobId, "hash_mismatch", "Hash berkas tidak cocok"));
        }
        if (!_byHash.TryGetValue(request.Payload.Sha256, out var recorded))
        {
            return Task.FromResult(Failed(jobId, "unsupported_format", "Format laporan tidak dikenali"));
        }
        var result = JsonSerializer.Deserialize(File.ReadAllBytes(recorded), EngineImportJsonContext.Default.ImportParseResult);
        return Task.FromResult(new EngineJobStatus(EngineContract.Version, jobId, "succeeded", "correlating", new EngineJobProgress(result!.RawResults.Count, result.RawResults.Count), result, null, null));
    }

    public Task<EngineJobStatus> CancelJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        Cancelled.Add(jobId);
        return Task.FromResult(new EngineJobStatus(EngineContract.Version, jobId, "cancelled", null, null, null, null, null));
    }

    public Task<ToolInventory> GetToolsAsync(bool probeVersions, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ToolInventory("replay", "not_available", [], []));

    public Task<EngineHealth> GetHealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<EngineHardware> GetHardwareAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<EngineProcessStats> GetProcessStatsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<EngineCapabilityList> GetCapabilitiesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    private static EngineJobStatus Failed(string jobId, string code, string title) =>
        new(EngineContract.Version, jobId, "failed", null, null, null, null, new EngineProblem($"urn:cybernalar:ipc:{code}", title, 415, code, null, null, false));

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
}
