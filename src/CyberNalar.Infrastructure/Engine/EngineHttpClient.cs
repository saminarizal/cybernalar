using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using CyberNalar.Application.Engine;

namespace CyberNalar.Infrastructure.Engine;

/// <summary>Klien HTTP ke engine lokal; membangun ulang HttpClient bila koneksi (port/token) berubah.</summary>
public sealed class EngineHttpClient(IEngineHost host) : IEngineClient, IDisposable
{
    private HttpClient? _http;
    private EngineHandshake? _boundTo;
    private HttpClient? _longHttp;
    private EngineHandshake? _longBoundTo;

    public Task<EngineHealth> GetHealthAsync(CancellationToken cancellationToken = default) =>
        GetAsync("v1/health", EngineJsonContext.Default.EngineHealth, cancellationToken);

    public Task<EngineHardware> GetHardwareAsync(CancellationToken cancellationToken = default) =>
        GetAsync("v1/system/hardware", EngineJsonContext.Default.EngineHardware, cancellationToken);

    public Task<EngineProcessStats> GetProcessStatsAsync(CancellationToken cancellationToken = default) =>
        GetAsync("v1/system/process", EngineJsonContext.Default.EngineProcessStats, cancellationToken);

    public Task<EngineCapabilityList> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        GetAsync("v1/capabilities", EngineJsonContext.Default.EngineCapabilityList, cancellationToken);

    public async Task SetWorkspaceAsync(string rootPath, CancellationToken cancellationToken = default)
    {
        using var content = JsonContent.Create(new WorkspaceRootRequest(rootPath), EngineImportJsonContext.Default.WorkspaceRootRequest);
        using var response = await Client().PutAsync(new Uri("v1/workspace", UriKind.Relative), content, cancellationToken).ConfigureAwait(false);
        await EnsureJobSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<EngineJobStatus> SubmitImportAsync(EngineImportJobRequest request, CancellationToken cancellationToken = default)
    {
        using var content = JsonContent.Create(request, EngineImportJsonContext.Default.EngineImportJobRequest);
        using var response = await Client().PostAsync(new Uri("v1/jobs", UriKind.Relative), content, cancellationToken).ConfigureAwait(false);
        return await ReadJobAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<EngineJobStatus> GetJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        using var response = await Client().GetAsync(new Uri($"v1/jobs/{Uri.EscapeDataString(jobId)}", UriKind.Relative), cancellationToken).ConfigureAwait(false);
        return await ReadJobAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<EngineJobStatus> CancelJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        using var response = await Client().PostAsync(new Uri($"v1/jobs/{Uri.EscapeDataString(jobId)}/cancel", UriKind.Relative), content: null, cancellationToken).ConfigureAwait(false);
        return await ReadJobAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public Task<ToolInventory> GetToolsAsync(bool probeVersions, CancellationToken cancellationToken = default) =>
        GetAsync(probeVersions ? "v1/tools?probe_versions=true" : "v1/tools", EngineImportJsonContext.Default.ToolInventory, cancellationToken);

    public async Task<JsonNode> SendJsonAsync(HttpMethod method, string path, JsonNode? body, string? providerCredential = null, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }
        if (!string.IsNullOrEmpty(providerCredential))
        {
            // Kredensial penyedia hanya sebagai header per permintaan (ADR-0013); tidak dicatat di log.
            request.Headers.TryAddWithoutValidation("X-CN-Provider-Credential", providerCredential);
        }
        using var response = await LongClient().SendAsync(request, cancellationToken).ConfigureAwait(false);
        await EnsureJobSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return JsonNode.Parse(text) ?? throw new EngineProblemException("The engine returned an empty body.");
    }

    private static async Task<EngineJobStatus> ReadJobAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await EnsureJobSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync(EngineImportJsonContext.Default.EngineJobStatus, cancellationToken).ConfigureAwait(false)
            ?? throw new EngineProblemException("The engine returned an empty job status.");
    }

    private static async Task EnsureJobSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        EngineProblem? problem = null;
        try
        {
            problem = await response.Content.ReadFromJsonAsync(EngineImportJsonContext.Default.EngineProblem, cancellationToken).ConfigureAwait(false);
        }
        catch (System.Text.Json.JsonException)
        {
            // Bukan problem+json (mis. 401 dari middleware autentikasi); dilaporkan sebagai galat HTTP di bawah.
        }
        if (problem is not null && !string.IsNullOrEmpty(problem.Code))
        {
            throw new EngineProblemException(problem);
        }
        var status = (int)response.StatusCode;
        var code = status switch { 401 => "unauthorized", 421 => "bad_host", 404 => "not_found", _ => "internal" };
        throw new EngineProblemException(new EngineProblem("urn:cybernalar:ipc:http", $"The engine responded with HTTP {status}", status, code, response.ReasonPhrase, null, status >= 500));
    }

    private async Task<T> GetAsync<T>(string path, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        var http = Client();
        using var response = await http.GetAsync(new Uri(path, UriKind.Relative), cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var envelope = await TryReadError(response, cancellationToken).ConfigureAwait(false);
            throw new EngineApiException((int)response.StatusCode, envelope?.Error.Code ?? "HTTP_ERROR", envelope?.Error.Message ?? response.ReasonPhrase ?? "error");
        }
        return await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false)
            ?? throw new EngineApiException((int)response.StatusCode, "EMPTY_BODY", "Engine returned an empty body.");
    }

    private static async Task<EngineErrorEnvelope?> TryReadError(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync(EngineJsonContext.Default.EngineErrorEnvelope, ct).ConfigureAwait(false);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Klien untuk panggilan AI/prioritas/basis pengetahuan: uji koneksi penyedia dapat memakan waktu.</summary>
    private HttpClient LongClient()
    {
        var connection = host.Connection ?? throw new InvalidOperationException("AI Engine is not running.");
        if (_longHttp is null || !ReferenceEquals(_longBoundTo, connection))
        {
            _longHttp?.Dispose();
            _longHttp = EngineProcessManager.CreateHttpClient(connection, TimeSpan.FromMinutes(15));
            _longBoundTo = connection;
        }
        return _longHttp;
    }

    private HttpClient Client()
    {
        var connection = host.Connection ?? throw new InvalidOperationException("AI Engine is not running.");
        if (_http is null || !ReferenceEquals(_boundTo, connection))
        {
            _http?.Dispose();
            _http = EngineProcessManager.CreateHttpClient(connection, TimeSpan.FromSeconds(30));
            _boundTo = connection;
        }
        return _http;
    }

    public void Dispose()
    {
        _http?.Dispose();
        _longHttp?.Dispose();
    }
}

public sealed class EngineApiException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}
