using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain;
using CyberNalar.Domain.Ai;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Application.Ai;

/// <summary>
/// Prioritas risiko kontekstual (ADR-0022): engine menghitung TOPSIS (kandidat) atau prio-v1/severity (baseline)
/// secara deterministik; hasilnya dibekukan append-only bersama bobot, kriteria, dan penjelasan per temuan.
/// Severity teknis selalu disimpan dan ditampilkan terpisah dari peringkat kontekstual.
/// </summary>
public sealed class PrioritizationService(IAiRepository ai, IWorkspaceManager workspaces, EngineJobRunner jobs, IEngineClient engine, IClock clock, IDataChangeNotifier changes)
{
    public Task<PriorityRankingView?> LatestAsync(string projectId, CancellationToken cancellationToken = default) => ai.LatestPriorityRankingAsync(projectId, cancellationToken);

    public async Task<PriorityRankingView> RankAsync(string projectId, PriorityMethod method = PriorityMethod.Topsis, PriorityWeighting weighting = PriorityWeighting.Equal,
        bool useAiHypothesis = true, bool withSensitivity = true, CancellationToken cancellationToken = default)
    {
        if (weighting is PriorityWeighting.Ahp or PriorityWeighting.Custom)
        {
            throw new DomainRuleException("Bobot AHP dan kustom belum dapat diisi dari aplikasi; pakai bobot sama atau entropi.");
        }
        var ws = workspaces.Current ?? throw new InvalidOperationException("Workspace belum dibuka.");
        var facts = await ai.PriorityFactsAsync(projectId, cancellationToken).ConfigureAwait(false);
        if (facts.Count == 0)
        {
            throw new DomainRuleException("Proyek belum memiliki temuan untuk diperingkat.");
        }
        var handshake = await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);
        var body = new JsonObject
        {
            ["findings"] = new JsonArray(facts.Select(ToEngine).ToArray()),
            ["method"] = Method(method),
            ["weighting"] = AiAnalysisService.Snake(weighting.ToString()),
            ["missing"] = "mean",
            ["use_ai_hypothesis"] = useAiHypothesis,
            ["with_sensitivity"] = withSensitivity && method == PriorityMethod.Topsis && facts.Count >= 2,
            ["top_k"] = 10,
        };
        var res = (JsonObject)await engine.SendJsonAsync(HttpMethod.Post, "v1/prioritize", body, null, cancellationToken).ConfigureAwait(false);
        var id = Guid.CreateVersion7().ToString();
        var items = (res["items"] as JsonArray ?? []).OfType<JsonObject>().Select(i => (
            FindingId: i["finding_id"]!.GetValue<string>(),
            Rank: i["rank"]!.GetValue<int>(),
            Score: i["score"]!.GetValue<double>(),
            TechnicalSeverity: i["technical_severity"]?.GetValue<double?>(),
            ComponentsJson: i["components"]?.ToJsonString() ?? "[]",
            WhyJson: i["why"]?.ToJsonString() ?? "{}")).ToList();
        var criteria = new JsonObject
        {
            ["criteria"] = res["criteria"]?.DeepClone(),
            ["dropped"] = res["dropped_criteria"]?.DeepClone(),
            ["variance"] = res["criterion_variance"]?.DeepClone(),
            ["definitions"] = res["criteria_definitions"]?.DeepClone(),
            ["note"] = res["note"]?.DeepClone(),
        };
        JsonObject? sensitivity = null;
        if (res["sensitivity"] is JsonObject sens)
        {
            sensitivity = new JsonObject { ["sensitivity"] = sens.DeepClone(), ["rank_reversal"] = res["rank_reversal"]?.DeepClone() };
        }
        await ai.SavePriorityRankingAsync(new NewPriorityRanking(id, projectId, method, res["method_version"]?.GetValue<string>() ?? "?", weighting,
            res["weights"]?.ToJsonString() ?? "{}", criteria.ToJsonString(), "mean", useAiHypothesis, sensitivity?.ToJsonString(),
            res["excluded"]?.ToJsonString() ?? "[]", handshake.Version, clock.UtcNow, items), cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("finding", projectId));
        return await ai.LatestPriorityRankingAsync(projectId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Peringkat tidak tersimpan.");
    }

    public static string Method(PriorityMethod method) => method switch
    {
        PriorityMethod.Topsis => "topsis",
        PriorityMethod.PrioV1 => "prio_v1",
        _ => "severity_only",
    };

    private static JsonNode ToEngine(PriorityFacts f)
    {
        var o = new JsonObject
        {
            ["finding_id"] = f.FindingId,
            ["reported_severity"] = f.Severity == Severity.None ? "unknown" : AiAnalysisService.Snake(f.Severity.ToString()),
            ["validation_status"] = AiAnalysisService.Snake(f.Validation.ToString()),
            ["tool_count"] = Math.Max(1, f.ToolCount),
        };
        if (f.ToolConfidence is "high" or "medium" or "low")
        {
            o["tool_confidence"] = f.ToolConfidence;
        }
        if (f.AiLabel is HypothesisLabel.LikelyTruePositive or HypothesisLabel.LikelyFalsePositive or HypothesisLabel.InsufficientEvidence)
        {
            o["ai_hypothesis"] = AiAnalysisService.Snake(f.AiLabel.Value.ToString());
        }
        if (f.AssetCriticality is { } c)
        {
            o["asset_criticality"] = c;
        }
        if (f.Kev is { } kev)
        {
            o["kev"] = kev;
        }
        if (f.Epss is { } epss)
        {
            o["epss"] = epss;
        }
        return o;
    }
}
