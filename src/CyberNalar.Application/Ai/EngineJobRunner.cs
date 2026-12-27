using System.Text.Json.Nodes;
using CyberNalar.Application.Engine;

namespace CyberNalar.Application.Ai;

public sealed record AiJobProgress(string Stage, int Done, int? Total);

/// <summary>Menjalankan job engine kontrak 1.2 sampai selesai: kirim, pantau, batalkan bila diminta, laporkan galat.</summary>
public sealed class EngineJobRunner(IEngineClient engine, IEngineHost host)
{
    public const string Contract = "1.2";

    public async Task<EngineHandshake> EnsureEngineAsync(string workspaceRoot, CancellationToken cancellationToken)
    {
        if (host.State == EngineState.NotConfigured)
        {
            throw new AiOperationException("model_unavailable", "The local AI Engine is not configured.");
        }
        var handshake = host.State == EngineState.Running && host.Connection is { } running
            ? running
            : await host.StartAsync(cancellationToken).ConfigureAwait(false);
        await engine.SetWorkspaceAsync(workspaceRoot, cancellationToken).ConfigureAwait(false);
        return handshake;
    }

    public async Task<JsonObject> RunAsync(string kind, JsonObject payload, string? credential, IProgress<AiJobProgress>? progress, CancellationToken cancellationToken, string contract = Contract, string? jobId = null)
    {
        jobId ??= Guid.CreateVersion7().ToString();
        var request = new JsonObject { ["contract"] = contract, ["job_id"] = jobId, ["kind"] = kind, ["payload"] = payload };
        var status = (JsonObject)await engine.SendJsonAsync(HttpMethod.Post, "v1/jobs", request, credential, cancellationToken).ConfigureAwait(false);
        var delay = TimeSpan.FromMilliseconds(200);
        try
        {
            while (!IsTerminal(status))
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 1.5, 2000));
                status = (JsonObject)await engine.SendJsonAsync(HttpMethod.Get, $"v1/jobs/{jobId}", null, null, cancellationToken).ConfigureAwait(false);
                if (status["progress"] is JsonObject p)
                {
                    progress?.Report(new AiJobProgress(status["stage"]?.GetValue<string>() ?? "running", p["done"]?.GetValue<int>() ?? 0, p["total"]?.GetValue<int?>()));
                }
            }
        }
        catch (OperationCanceledException)
        {
            try
            {
                await engine.SendJsonAsync(HttpMethod.Post, $"v1/jobs/{jobId}/cancel", null, null, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is EngineProblemException or HttpRequestException or InvalidOperationException)
            {
                // Engine sudah berhenti atau job sudah selesai; pembatalan lokal tetap berlaku.
            }
            throw;
        }
        var state = status["status"]?.GetValue<string>();
        if (state == "succeeded" && status["result"] is JsonObject result)
        {
            return result;
        }
        throw ToProblem(status["error"] as JsonObject, state == "cancelled");
    }

    private static bool IsTerminal(JsonObject status) => status["status"]?.GetValue<string>() is "succeeded" or "failed" or "cancelled";

    public static EngineProblemException ToProblem(JsonObject? error, bool cancelled = false)
    {
        if (error is null)
        {
            return new EngineProblemException(cancelled ? "Job cancelled." : "The engine job failed without details.");
        }
        return new EngineProblemException(new EngineProblem(
            error["type"]?.GetValue<string>() ?? "urn:cybernalar:ipc:internal",
            error["title"]?.GetValue<string>() ?? "Engine error",
            error["status"]?.GetValue<int>() ?? 500,
            error["code"]?.GetValue<string>() ?? "internal",
            error["detail"]?.GetValue<string>(),
            null,
            error["retriable"]?.GetValue<bool>() ?? false));
    }
}
