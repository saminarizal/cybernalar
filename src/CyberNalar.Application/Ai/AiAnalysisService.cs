using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain;
using CyberNalar.Domain.Ai;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Application.Ai;

/// <summary>
/// Analisis AI berbasis bukti (ADR-0020, ADR-0021): penjelasan temuan, analisis bukti, hipotesis positif palsu,
/// saran CWE, rujukan, remediasi, korelasi, dan ringkasan asesmen. Setiap analisis disimpan append-only beserta
/// rujukan dan versinya. Analisis AI tidak pernah mengubah status validasi; hipotesis yang tidak lolos grounding
/// disimpan tanpa label.
/// </summary>
public sealed class AiAnalysisService(
    IAiRepository ai,
    IFindingQueries findings,
    IEvidenceRepository evidence,
    IWorkspaceManager workspaces,
    ISecretStore secrets,
    EngineJobRunner jobs,
    IEngineClient engine,
    IClock clock,
    IDataChangeNotifier changes)
{
    public const int MaxEvidenceItems = 20;

    public Task<AiProviderSettings> GetSettingsAsync(CancellationToken cancellationToken = default) => ai.GetSettingsAsync(cancellationToken);

    /// <summary>Menyimpan pengaturan. Kredensial (bila ada) hanya ke penyimpan rahasia, tidak ke database.</summary>
    public async Task SaveSettingsAsync(AiProviderSettings settings, string? credential, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Validate(settings);
        await ai.SaveSettingsAsync(settings, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(credential))
        {
            await secrets.SetAsync(settings.CredentialKey, credential.Trim()).ConfigureAwait(false);
        }
        var details = new JsonObject { ["kind"] = settings.Kind, ["model"] = settings.Model, ["locality"] = settings.Locality.ToString().ToLowerInvariant(), ["credential_provided"] = !string.IsNullOrWhiteSpace(credential) };
        await ai.AuditAsync("ai.settings.updated", "workspace", workspaces.Current?.Id ?? "-", null, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> HasCredentialAsync(AiProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return !string.IsNullOrEmpty(await secrets.GetAsync(settings.CredentialKey).ConfigureAwait(false));
    }

    public async Task<AiConnectionResult> TestConnectionAsync(AiProviderSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Validate(settings);
        var ws = Workspace();
        if (settings.Locality == AiLocality.Remote && ws.OfflineMode)
        {
            return new AiConnectionResult(false, settings.Locality, false, null, 0, [], "Mode luring workspace aktif: penyedia jarak jauh tidak dihubungi.");
        }
        await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);
        var credential = settings.Locality == AiLocality.Remote ? await secrets.GetAsync(settings.CredentialKey).ConfigureAwait(false) : null;
        try
        {
            var res = await engine.SendJsonAsync(HttpMethod.Post, "v1/ai/providers/test", new JsonObject { ["provider"] = settings.ToEngine() }, credential, cancellationToken).ConfigureAwait(false);
            var models = res["models"]?.AsArray().Select(m => m?["name"]?.GetValue<string>() ?? string.Empty).Where(n => n.Length > 0).ToList() ?? [];
            return new AiConnectionResult(res["reachable"]?.GetValue<bool>() ?? false, settings.Locality, res["model_available"]?.GetValue<bool>() ?? false,
                res["embed_model_available"]?.GetValue<bool?>(), res["latency_ms"]?.GetValue<double>() ?? 0, models, null);
        }
        catch (EngineProblemException ex)
        {
            return new AiConnectionResult(false, settings.Locality, false, null, 0, [], ex.Problem.Describe());
        }
    }

    public Task<IReadOnlyList<AiModelView>> ListModelsAsync(CancellationToken cancellationToken = default) => ai.ListModelsAsync(cancellationToken);

    public Task<IReadOnlyList<ConsentView>> ConsentsAsync(string projectId, CancellationToken cancellationToken = default) => ai.ConsentsAsync(projectId, cancellationToken);

    /// <summary>Persetujuan per proyek untuk mengirim data analisis ke model jarak jauh (wajib kedaluwarsa).</summary>
    public async Task<ConsentView> GrantConsentAsync(string projectId, AiProviderSettings settings, int days, string redactionProfile, IReadOnlyList<string> dataCategories, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(dataCategories);
        if (settings.Locality != AiLocality.Remote)
        {
            throw new DomainRuleException("Persetujuan hanya diperlukan untuk model jarak jauh.");
        }
        if (days is < 1 or > 90)
        {
            throw new DomainRuleException("Masa berlaku persetujuan 1 sampai 90 hari.");
        }
        if (redactionProfile is not ("standard" or "strict") || dataCategories.Count == 0)
        {
            throw new DomainRuleException("Pilih profil redaksi dan minimal satu kategori data.");
        }
        var now = clock.UtcNow;
        var modelId = await EnsureModelAsync(settings, cancellationToken).ConfigureAwait(false);
        var id = Guid.CreateVersion7().ToString();
        await ai.AddConsentAsync(new NewConsent(id, projectId, modelId, "analysis", dataCategories, redactionProfile, now, now.AddDays(days)), cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("ai", projectId));
        return (await ai.ConsentsAsync(projectId, cancellationToken).ConfigureAwait(false)).First(c => c.Id == id);
    }

    public async Task RevokeConsentAsync(string projectId, string consentId, CancellationToken cancellationToken = default)
    {
        await ai.RevokeConsentAsync(consentId, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("ai", projectId));
    }

    public Task<IReadOnlyList<AiQueueItem>> QueueAsync(string projectId, CancellationToken cancellationToken = default) => ai.QueueAsync(projectId, cancellationToken);

    /// <summary>Riwayat versi analisis AI untuk satu temuan (terbaru dulu), dengan rujukan dan tinjauannya.</summary>
    public Task<IReadOnlyList<AiAnalysisView>> HistoryAsync(string findingId, CancellationToken cancellationToken = default) => ai.AnalysesAsync(findingId, cancellationToken);

    public async Task<AiAnalysisView> AnalyzeFindingAsync(string findingId, bool useRetrieval = true, IProgress<AiJobProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var detail = await findings.GetAsync(findingId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Temuan tidak ditemukan.");
        var run = await PrepareAsync(detail.Summary.ProjectId, cancellationToken).ConfigureAwait(false);
        var payload = BasePayload(run, useRetrieval);
        payload["findings"] = new JsonArray(await BuildInputAsync(detail, cancellationToken).ConfigureAwait(false));
        var result = await jobs.RunAsync("ai.finding_analysis", payload, run.Credential, progress, cancellationToken).ConfigureAwait(false);
        var id = await PersistAsync(First(result), run, "finding_analysis", findingId, null, null, detail.Summary.ProjectId, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("finding", detail.Summary.ProjectId));
        return await ai.GetAnalysisAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Analisis tidak tersimpan.");
    }

    /// <summary>Korelasi: apakah dua temuan berakar sama. Hasilnya hipotesis; penggabungan tetap keputusan analis.</summary>
    public async Task<AiAnalysisView> ReviewCorrelationAsync(string findingId, string otherFindingId, IProgress<AiJobProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var first = await findings.GetAsync(findingId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Temuan tidak ditemukan.");
        var second = await findings.GetAsync(otherFindingId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Temuan pembanding tidak ditemukan.");
        if (first.Summary.ProjectId != second.Summary.ProjectId)
        {
            throw new DomainRuleException("Kedua temuan harus berada di proyek yang sama.");
        }
        var run = await PrepareAsync(first.Summary.ProjectId, cancellationToken).ConfigureAwait(false);
        var payload = BasePayload(run, useRetrieval: false);
        payload["pairs"] = new JsonArray(new JsonArray(await BuildInputAsync(first, cancellationToken).ConfigureAwait(false), await BuildInputAsync(second, cancellationToken).ConfigureAwait(false)));
        var result = await jobs.RunAsync("ai.correlation_review", payload, run.Credential, progress, cancellationToken).ConfigureAwait(false);
        var id = await PersistAsync(First(result), run, "correlation_review", findingId, otherFindingId, null, first.Summary.ProjectId, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("finding", first.Summary.ProjectId));
        return await ai.GetAnalysisAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Analisis tidak tersimpan.");
    }

    /// <summary>Ringkasan asesmen yang dapat dijelaskan: butir terverifikasi hanya dari temuan yang dikonfirmasi manusia.</summary>
    public async Task<AiAnalysisView> SummarizeAssessmentAsync(string projectId, string assessmentId, IProgress<AiJobProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var page = await findings.ListAsync(new FindingQuery { ProjectId = projectId, AssessmentId = assessmentId, Limit = 200 }, cancellationToken).ConfigureAwait(false);
        if (page.Items.Count == 0)
        {
            throw new DomainRuleException("Asesmen belum memiliki temuan untuk diringkas.");
        }
        var run = await PrepareAsync(projectId, cancellationToken).ConfigureAwait(false);
        var payload = BasePayload(run, useRetrieval: false);
        payload["assessment_id"] = assessmentId;
        payload["items"] = new JsonArray(page.Items.Select(i => (JsonNode)new JsonObject
        {
            ["finding_id"] = i.Id,
            ["title"] = i.Title,
            ["severity"] = Snake(i.Severity.ToString()),
            ["cwe_ids"] = new JsonArray(ParseCwes(i.Cwe).Select(c => (JsonNode)c).ToArray()),
            ["validation_status"] = Snake(i.Validation.ToString()),
            ["ai_hypothesis"] = i.Hypothesis is { } h ? Snake(h.ToString()) : null,
        }).ToArray());
        var result = await jobs.RunAsync("ai.assessment_summary", payload, run.Credential, progress, cancellationToken).ConfigureAwait(false);
        var id = await PersistAsync(First(result), run, "assessment_summary", null, null, assessmentId, projectId, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("assessment", projectId));
        return await ai.GetAnalysisAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Analisis tidak tersimpan.");
    }

    /// <summary>Tinjauan manusia atas analisis AI. Tidak mengubah status validasi temuan.</summary>
    public async Task ReviewAsync(string analysisId, AiReviewVerdict verdict, string? note, IReadOnlyList<AiReviewItem> items, CancellationToken cancellationToken = default)
    {
        var projectId = await ai.AnalysisProjectAsync(analysisId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Analisis AI tidak ditemukan.");
        var review = AiAnalysisReview.Create(verdict, note, items);
        await ai.AddReviewAsync(new NewAiReview(Guid.CreateVersion7().ToString(), analysisId, projectId, review, clock.UtcNow), cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("finding", projectId));
    }

    // ---------------------------------------------------------------- internal

    private sealed record RunContext(AiProviderSettings Settings, string ModelId, string? Credential, ConsentView? Consent, EngineHandshake Engine);

    private Domain.Workspaces.WorkspaceProfile Workspace() => workspaces.Current ?? throw new InvalidOperationException("Workspace belum dibuka.");

    private async Task<RunContext> PrepareAsync(string projectId, CancellationToken cancellationToken)
    {
        var ws = Workspace();
        var settings = await ai.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        Validate(settings);
        var modelId = await EnsureModelAsync(settings, cancellationToken).ConfigureAwait(false);
        string? credential = null;
        ConsentView? consent = null;
        if (settings.Locality == AiLocality.Remote)
        {
            if (ws.OfflineMode)
            {
                throw new DomainRuleException("Mode luring workspace aktif: model jarak jauh dinonaktifkan. Pakai model Ollama lokal atau matikan mode luring.");
            }
            var now = clock.UtcNow;
            consent = (await ai.ConsentsAsync(projectId, cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(c => c.ModelId == modelId && c.Purpose == "analysis" && c.IsActive(now))
                ?? throw new DomainRuleException("Model jarak jauh membutuhkan persetujuan proyek yang masih berlaku (Pengaturan > Model AI).");
            credential = await secrets.GetAsync(settings.CredentialKey).ConfigureAwait(false);
        }
        var handshake = await jobs.EnsureEngineAsync(ws.RootPath, cancellationToken).ConfigureAwait(false);
        return new RunContext(settings, modelId, credential, consent, handshake);
    }

    private Task<string> EnsureModelAsync(AiProviderSettings s, CancellationToken cancellationToken) =>
        ai.EnsureModelAsync(s.Model, Host(s.BaseUrl) ?? "-", "llm_analyst", s.Kind, s.Locality, Host(s.BaseUrl), clock.UtcNow, cancellationToken);

    private static JsonObject BasePayload(RunContext run, bool useRetrieval)
    {
        var payload = new JsonObject
        {
            ["provider"] = run.Settings.ToEngine(),
            ["retrieval"] = new JsonObject { ["enabled"] = useRetrieval, ["top_k"] = 4, ["mode"] = "hybrid" },
            ["seed"] = 7,
            ["temperature"] = 0.0,
            ["redaction_profile"] = run.Consent?.RedactionProfile ?? "standard",
        };
        if (useRetrieval && run.Settings.EmbeddingProvider() is { } embedding)
        {
            payload["embedding_provider"] = embedding;
        }
        if (run.Consent is { } c)
        {
            payload["consent"] = new JsonObject
            {
                ["consent_id"] = c.Id,
                ["expires_at"] = c.ExpiresAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                ["data_categories"] = new JsonArray(c.DataCategories.Select(d => (JsonNode)d).ToArray()),
            };
        }
        return payload;
    }

    private static JsonObject First(JsonObject result) =>
        result["analyses"] is JsonArray { Count: > 0 } list && list[0] is JsonObject rec ? rec : throw new AiOperationException("model_output_invalid", "Engine tidak mengembalikan analisis.");

    private async Task<JsonObject> BuildInputAsync(FindingDetail detail, CancellationToken cancellationToken)
    {
        var items = new JsonArray();
        var cwes = new SortedSet<int>();
        var tools = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var raw in await findings.RawResultsAsync(detail.Summary.Id, cancellationToken).ConfigureAwait(false))
        {
            foreach (var c in raw.CweIds)
            {
                cwes.Add(c);
            }
            if (raw.Tool is { } tool)
            {
                tools.Add(tool);
            }
            if (items.Count >= MaxEvidenceItems)
            {
                break;
            }
            var text = new StringBuilder()
                .Append(CultureInfo.InvariantCulture, $"{raw.Tool ?? "alat"} rule {raw.RuleId ?? "-"}")
                .Append(CultureInfo.InvariantCulture, $" (CWE {(raw.CweIds.Count == 0 ? "-" : string.Join(", ", raw.CweIds))}, severity {Snake(raw.ReportedSeverity.ToString())}, confidence {raw.ReportedConfidence ?? "-"})")
                .Append(CultureInfo.InvariantCulture, $" at {raw.Location ?? raw.Package ?? raw.WebRequest ?? "lokasi tidak dilaporkan"}: {raw.Message ?? "(tanpa pesan)"}")
                .ToString();
            items.Add(Evidence("scanner_result", $"{raw.Tool} {raw.RuleId}", text));
            if (!string.IsNullOrWhiteSpace(raw.Snippet) && items.Count < MaxEvidenceItems)
            {
                items.Add(Evidence("code_snippet", raw.Location ?? "potongan dari laporan alat", raw.Snippet));
            }
        }
        foreach (var e in await evidence.ListAsync(new EvidenceQuery { FindingId = detail.Summary.Id }, cancellationToken).ConfigureAwait(false))
        {
            if (items.Count >= MaxEvidenceItems || string.IsNullOrWhiteSpace(e.Summary) || e.Type is EvidenceType.RawResult or EvidenceType.Attachment or EvidenceType.ToolLog)
            {
                continue;
            }
            var kind = e.Type switch { EvidenceType.HttpExchange => "http_exchange", EvidenceType.CodeSnippet => "code_snippet", _ => "analyst_note" };
            items.Add(Evidence(kind, e.Origin == EvidenceOrigin.Analyst ? "catatan analis" : "bukti impor", e.Summary));
        }
        if (items.Count == 0)
        {
            throw new DomainRuleException("Temuan tidak memiliki bukti yang dapat dianalisis.");
        }
        return new JsonObject
        {
            ["finding_id"] = detail.Summary.Id,
            ["title"] = Clip(detail.Summary.Title, 500),
            ["category"] = Snake(detail.Summary.Type.ToString()),
            ["cwe_ids"] = new JsonArray(cwes.Take(10).Select(c => (JsonNode)c).ToArray()),
            ["reported_severity"] = detail.Summary.Severity == Severity.None ? "unknown" : Snake(detail.Summary.Severity.ToString()),
            ["tools"] = new JsonArray(tools.Take(10).Select(t => (JsonNode)Clip(t, 60)).ToArray()),
            ["validation_status"] = Snake(detail.Summary.Validation.ToString()),
            ["evidence"] = items,
        };
    }

    private static JsonObject Evidence(string kind, string? source, string text) => new()
    {
        ["kind"] = kind,
        ["source"] = Clip(string.IsNullOrWhiteSpace(source) ? kind : source.Trim(), 200),
        ["text"] = Clip(text, 12000),
    };

    private async Task<string> PersistAsync(JsonObject rec, RunContext run, string kind, string? findingId, string? relatedId, string? assessmentId, string projectId, CancellationToken cancellationToken)
    {
        var status = rec["status"]?.GetValue<string>() ?? "failed";
        var output = rec["output"] as JsonObject;
        string? label = null;
        if (kind == "finding_analysis" && status == "completed" && output?["assessment"] is JsonObject assess
            && assess["grounded"]?.GetValue<bool>() == true)
        {
            // Hipotesis hanya menjadi label bila didukung bukti yang lolos grounding.
            label = assess["hypothesis"]?.GetValue<string>();
        }
        var previous = await ai.LatestAnalysisAsync(findingId, assessmentId, kind, cancellationToken).ConfigureAwait(false);
        var references = (rec["references"] as JsonArray ?? []).OfType<JsonObject>().Select(r => new AiReferenceView(
            r["id"]!.GetValue<string>(), r["chunk_id"]!.GetValue<string>(), r["source_id"]!.GetValue<string>(), r["version"]!.GetValue<string>(),
            r["title"]?.GetValue<string>() ?? string.Empty, r["section"]?.GetValue<string>() ?? string.Empty, r["uri"]?.GetValue<string>() ?? string.Empty,
            r["license"]?.GetValue<string>() ?? string.Empty, r["score"]?.GetValue<double>(), r["cited"]?.GetValue<bool>() ?? false)).ToList();
        var id = Guid.CreateVersion7().ToString();
        var dataLeft = rec["data_left_device"]?.GetValue<bool>() ?? run.Settings.Locality == AiLocality.Remote;
        await ai.SaveAnalysisAsync(new NewAiAnalysis(
            id, findingId, relatedId, assessmentId, projectId, run.ModelId, kind, status == "completed" ? "completed" : "failed", label,
            label is null ? "none" : "evidence_citation",
            output?["summary"]?.GetValue<string>() ?? output?["overview"]?.GetValue<string>() ?? output?["rationale"]?.GetValue<string>(),
            output?.ToJsonString(), rec["grounding"]?.ToJsonString(), rec["usage"]?.ToJsonString(), rec["retrieval"]?.ToJsonString(),
            rec["prompt"]?["version"]?.GetValue<string>(), rec["prompt"]?["sha256"]?.GetValue<string>(), rec["kb_snapshot_id"]?.GetValue<string>(),
            rec["input_fingerprint"]?.GetValue<string>() ?? new string('0', 64), rec["seed"]?.GetValue<int>(), rec["engine_version"]?.GetValue<string>() ?? run.Engine.Version,
            dataLeft, dataLeft ? run.Consent?.Id : null, status == "completed" ? null : rec["error_code"]?.GetValue<string>() ?? "failed",
            (previous?.VersionNo ?? 0) + 1, previous?.Id, clock.UtcNow, references), cancellationToken).ConfigureAwait(false);
        return id;
    }

    private static void Validate(AiProviderSettings s)
    {
        if (!AiLocalityRule.ProviderKinds.Contains(s.Kind))
        {
            throw new DomainRuleException("Jenis penyedia tidak dikenal.");
        }
        if (!Uri.TryCreate(s.BaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new DomainRuleException("Alamat penyedia harus URL http(s) lengkap.");
        }
        if (string.IsNullOrWhiteSpace(s.Model) || s.Model.Length > 200)
        {
            throw new DomainRuleException("Nama model wajib diisi.");
        }
    }

    private static string? Host(string baseUrl) => Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) ? $"{u.Host}:{u.Port}" : null;

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];

    internal static string Snake(string pascal)
    {
        var sb = new StringBuilder(pascal.Length + 4);
        for (var i = 0; i < pascal.Length; i++)
        {
            var ch = pascal[i];
            if (char.IsUpper(ch) && i > 0)
            {
                sb.Append('_');
            }
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    internal static IEnumerable<int> ParseCwes(string text) =>
        text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.StartsWith("CWE-", StringComparison.OrdinalIgnoreCase) ? t[4..] : t)
            .Select(t => int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .Where(n => n > 0).Distinct().Take(10);
}
