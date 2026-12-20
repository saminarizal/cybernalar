using System.Text.Json.Nodes;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Ai;
using CyberNalar.Domain.Ai;
using CyberNalar.Domain.Findings;
using Microsoft.Data.Sqlite;

namespace CyberNalar.Infrastructure.Persistence.Repositories;

/// <summary>
/// Penyimpanan AI (migrasi 0003): pengaturan penyedia (tanpa kredensial), model terdaftar, persetujuan cloud,
/// analisis append-only dengan rujukan, tinjauan manusia, dan peringkat prioritas. Setiap tulisan diaudit di
/// transaksi yang sama.
/// </summary>
public sealed class AiRepository(WorkspaceDatabase db, IClock clock) : IAiRepository
{
    private const string SettingsKey = "ai.provider";

    private const string AnalysisColumns = """
        a.id, a.finding_id, a.assessment_id, a.analysis_kind, a.status, a.label, a.error_code, a.output_json, a.grounding_json, a.usage_json,
        m.name, m.provider, m.locality, a.data_left_device, a.prompt_version, a.kb_snapshot_id, a.version_no, a.created_at
        """;

    public Task<AiProviderSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command("SELECT value_json FROM application_settings WHERE key = $k").With("$k", SettingsKey);
            var json = (await cmd.ReadAllAsync(r => r.GetString(0), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (json is null || JsonNode.Parse(json) is not JsonObject o)
            {
                return AiProviderSettings.Default;
            }
            var d = AiProviderSettings.Default;
            return new AiProviderSettings(
                o["kind"]?.GetValue<string>() ?? d.Kind,
                o["base_url"]?.GetValue<string>() ?? d.BaseUrl,
                o["model"]?.GetValue<string>() ?? d.Model,
                o["embed_model"]?.GetValue<string>(),
                o["context_length"]?.GetValue<int>() ?? d.ContextLength,
                o["think"]?.GetValue<bool?>(),
                o["timeout_s"]?.GetValue<int>() ?? d.TimeoutSeconds);
        }, cancellationToken);

    public Task SaveSettingsAsync(AiProviderSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var value = new JsonObject
        {
            ["kind"] = settings.Kind,
            ["base_url"] = settings.BaseUrl,
            ["model"] = settings.Model,
            ["embed_model"] = settings.EmbedModel,
            ["context_length"] = settings.ContextLength,
            ["think"] = settings.Think,
            ["timeout_s"] = settings.TimeoutSeconds,
        };
        return db.WriteAsync(async (c, tx) =>
        {
            await using var cmd = c.Command("""
                INSERT INTO application_settings (key, value_json, value_type, is_secret_ref, updated_by, updated_at) VALUES ($k, $v, 'object', 0, $u, $t)
                ON CONFLICT(key) DO UPDATE SET value_json = excluded.value_json, updated_by = excluded.updated_by, updated_at = excluded.updated_at
                """, tx).With("$k", SettingsKey).With("$v", value.ToJsonString()).With("$u", Operator()).With("$t", DbValues.Time(clock.UtcNow));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<string> EnsureModelAsync(string name, string version, string kind, string provider, AiLocality locality, string? endpointHost, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            await using (var find = c.Command("SELECT id FROM ai_models WHERE name = $n AND version = $v AND provider = $p", tx).With("$n", name).With("$v", version).With("$p", provider))
            {
                var existing = (await find.ReadAllAsync(r => r.GetString(0), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
                if (existing is not null)
                {
                    return existing;
                }
            }
            var id = Guid.CreateVersion7().ToString();
            await using (var ins = c.Command("""
                INSERT INTO ai_models (id, name, version, kind, provider, locality, endpoint_host, enabled, registered_at)
                VALUES ($id, $n, $v, $k, $p, $l, $h, 1, $t)
                """, tx).With("$id", id).With("$n", name).With("$v", version).With("$k", kind).With("$p", provider)
                .With("$l", locality == AiLocality.Local ? "local" : "remote").With("$h", endpointHost).With("$t", DbValues.Time(now)))
            {
                await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject { ["name"] = name, ["provider"] = provider, ["locality"] = locality == AiLocality.Local ? "local" : "remote", ["endpoint"] = endpointHost };
            await db.AuditAsync(c, tx, clock, "ai.model.registered", "ai_model", id, null, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
            return id;
        }, cancellationToken);

    public Task<IReadOnlyList<AiModelView>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<AiModelView>>(async c =>
        {
            await using var cmd = c.Command("SELECT id, name, version, kind, provider, locality, endpoint_host, registered_at FROM ai_models ORDER BY registered_at DESC");
            return await cmd.ReadAllAsync(r => new AiModelView(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetString(5) == "local" ? AiLocality.Local : AiLocality.Remote, r.GetNullableString(6), DbValues.ParseTime(r.GetString(7))), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IReadOnlyList<ConsentView>> ConsentsAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<ConsentView>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT c.id, c.project_id, c.model_id, m.name, c.purpose, c.data_categories, c.redaction_profile, c.granted_at, c.expires_at, c.revoked_at
                FROM cloud_consents c JOIN ai_models m ON m.id = c.model_id WHERE c.project_id = $p ORDER BY c.granted_at DESC
                """).With("$p", projectId);
            return await cmd.ReadAllAsync(r => new ConsentView(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                (JsonNode.Parse(r.GetString(5)) as JsonArray ?? []).Select(x => x?.GetValue<string>() ?? string.Empty).ToList(), r.GetString(6),
                DbValues.ParseTime(r.GetString(7)), DbValues.ParseTime(r.GetString(8)), r.IsDBNull(9) ? null : DbValues.ParseTime(r.GetString(9))), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task AddConsentAsync(NewConsent consent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(consent);
        return db.WriteAsync(async (c, tx) =>
        {
            var categories = new JsonArray(consent.DataCategories.Select(d => (JsonNode)d).ToArray()).ToJsonString();
            await using (var cmd = c.Command("""
                INSERT INTO cloud_consents (id, project_id, model_id, purpose, data_categories, redaction_profile, granted_by, granted_at, expires_at)
                VALUES ($id, $p, $m, $pu, $dc, $r, $u, $g, $e)
                """, tx).With("$id", consent.Id).With("$p", consent.ProjectId).With("$m", consent.ModelId).With("$pu", consent.Purpose).With("$dc", categories)
                .With("$r", consent.RedactionProfile).With("$u", Operator()).With("$g", DbValues.Time(consent.GrantedAt)).With("$e", DbValues.Time(consent.ExpiresAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject { ["model_id"] = consent.ModelId, ["purpose"] = consent.Purpose, ["data_categories"] = JsonNode.Parse(categories), ["redaction_profile"] = consent.RedactionProfile, ["expires_at"] = DbValues.Time(consent.ExpiresAt) };
            await db.AuditAsync(c, tx, clock, "ai.consent.granted", "cloud_consent", consent.Id, consent.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task RevokeConsentAsync(string consentId, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        db.WriteAsync(async (c, tx) =>
        {
            string? project;
            await using (var p = c.Command("SELECT project_id FROM cloud_consents WHERE id = $id AND revoked_at IS NULL", tx).With("$id", consentId))
            {
                project = (await p.ReadAllAsync(r => r.GetString(0), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            }
            if (project is null)
            {
                throw new NotFoundException("Persetujuan tidak ditemukan atau sudah dicabut.");
            }
            await using (var cmd = c.Command("UPDATE cloud_consents SET revoked_at = $t WHERE id = $id", tx).With("$t", DbValues.Time(now)).With("$id", consentId))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await db.AuditAsync(c, tx, clock, "ai.consent.revoked", "cloud_consent", consentId, project, "{}", cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<(string Id, int VersionNo)?> LatestAnalysisAsync(string? findingId, string? assessmentId, string kind, CancellationToken cancellationToken = default) =>
        db.ReadAsync<(string, int)?>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT id, version_no FROM ai_analyses
                WHERE analysis_kind = $k AND (($f IS NOT NULL AND finding_id = $f) OR ($f IS NULL AND assessment_id = $a))
                ORDER BY created_at DESC, id DESC LIMIT 1
                """).With("$k", kind).With("$f", findingId).With("$a", assessmentId);
            var rows = await cmd.ReadAllAsync(r => (r.GetString(0), (int)r.GetInt64(1)), cancellationToken).ConfigureAwait(false);
            return rows.Count == 0 ? null : rows[0];
        }, cancellationToken);

    public Task SaveAnalysisAsync(NewAiAnalysis a, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(a);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                INSERT INTO ai_analyses (id, finding_id, related_finding_id, assessment_id, model_id, analysis_kind, status, label, explanation_method,
                  narration_text, output_json, grounding_json, usage_json, retrieval_json, prompt_version, prompt_sha256, kb_snapshot_id,
                  input_fingerprint, seed, engine_version, data_left_device, consent_id, error_code, version_no, supersedes_id, created_at)
                VALUES ($id, $f, $rf, $as, $m, $k, $s, $l, $em, $n, $o, $g, $u, $rt, $pv, $ps, $kb, $fp, $seed, $ev, $dl, $c, $err, $ver, $sup, $t)
                """, tx)
                .With("$id", a.Id).With("$f", a.FindingId).With("$rf", a.RelatedFindingId).With("$as", a.AssessmentId).With("$m", a.ModelId)
                .With("$k", a.Kind).With("$s", a.Status).With("$l", a.Label).With("$em", a.ExplanationMethod).With("$n", Clip(a.NarrationText, 4000))
                .With("$o", a.OutputJson).With("$g", a.GroundingJson).With("$u", a.UsageJson).With("$rt", a.RetrievalJson).With("$pv", a.PromptVersion)
                .With("$ps", a.PromptSha256 is { Length: 64 } ps ? ps : null).With("$kb", a.KbSnapshotId).With("$fp", a.InputFingerprint).With("$seed", a.Seed)
                .With("$ev", a.EngineVersion).With("$dl", a.DataLeftDevice ? 1 : 0).With("$c", a.ConsentId).With("$err", a.ErrorCode)
                .With("$ver", a.VersionNo).With("$sup", a.SupersedesId).With("$t", DbValues.Time(a.CreatedAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            foreach (var r in a.References)
            {
                await using var ref1 = c.Command("""
                    INSERT INTO ai_analysis_references (analysis_id, ref_id, chunk_id, source_id, source_version, title, section, uri, license, score, cited)
                    VALUES ($a, $r, $c, $s, $v, $t, $sec, $u, $l, $sc, $ci)
                    """, tx).With("$a", a.Id).With("$r", r.RefId).With("$c", r.ChunkId).With("$s", r.SourceId).With("$v", r.SourceVersion)
                    .With("$t", r.Title).With("$sec", r.Section).With("$u", r.Uri).With("$l", r.License).With("$sc", r.Score).With("$ci", r.Cited ? 1 : 0);
                await ref1.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var grounding = a.GroundingJson is null ? null : JsonNode.Parse(a.GroundingJson);
            var details = new JsonObject
            {
                ["kind"] = a.Kind,
                ["status"] = a.Status,
                ["label"] = a.Label,
                ["model_id"] = a.ModelId,
                ["data_left_device"] = a.DataLeftDevice,
                ["version_no"] = a.VersionNo,
                ["references"] = a.References.Count,
                ["citation_validity"] = grounding?["citation_validity"]?.DeepClone(),
            };
            await db.AuditAsync(c, tx, clock, "ai.analysis.created", "ai_analysis", a.Id, a.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<AiAnalysisView>> AnalysesAsync(string findingId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"""
                SELECT {AnalysisColumns} FROM ai_analyses a JOIN ai_models m ON m.id = a.model_id
                WHERE a.finding_id = $f OR a.related_finding_id = $f ORDER BY a.created_at DESC, a.id DESC LIMIT 100
                """).With("$f", findingId);
            var rows = await cmd.ReadAllAsync(MapAnalysis, cancellationToken).ConfigureAwait(false);
            var list = new List<AiAnalysisView>(rows.Count);
            foreach (var row in rows)
            {
                list.Add(await CompleteAsync(c, row, cancellationToken).ConfigureAwait(false));
            }
            return (IReadOnlyList<AiAnalysisView>)list;
        }, cancellationToken);

    public Task<AiAnalysisView?> GetAnalysisAsync(string analysisId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command($"SELECT {AnalysisColumns} FROM ai_analyses a JOIN ai_models m ON m.id = a.model_id WHERE a.id = $id").With("$id", analysisId);
            var row = (await cmd.ReadAllAsync(MapAnalysis, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            return row is null ? null : await CompleteAsync(c, row, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<string?> AnalysisProjectAsync(string analysisId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var cmd = c.Command("""
                SELECT COALESCE(f.project_id, s.project_id) FROM ai_analyses a
                LEFT JOIN findings f ON f.id = a.finding_id LEFT JOIN assessments s ON s.id = a.assessment_id WHERE a.id = $id
                """).With("$id", analysisId);
            return (await cmd.ReadAllAsync(r => r.GetNullableString(0), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        }, cancellationToken);

    public Task AddReviewAsync(NewAiReview review, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(review);
        var r = review.Review;
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("INSERT INTO ai_analysis_reviews (id, analysis_id, verdict, note, reviewed_by, reviewed_at) VALUES ($id, $a, $v, $n, $u, $t)", tx)
                .With("$id", review.Id).With("$a", review.AnalysisId).With("$v", Verdict(r.Verdict)).With("$n", r.Note).With("$u", Operator()).With("$t", DbValues.Time(review.ReviewedAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            foreach (var item in r.Items)
            {
                await using var ins = c.Command("INSERT INTO ai_review_items (review_id, item_path, verdict, note) VALUES ($r, $p, $v, $n)", tx)
                    .With("$r", review.Id).With("$p", item.ItemPath).With("$v", item.Verdict.ToString().ToLowerInvariant()).With("$n", item.Note);
                await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject
            {
                ["analysis_id"] = review.AnalysisId,
                ["verdict"] = Verdict(r.Verdict),
                ["items_agree"] = r.Items.Count(i => i.Verdict == AiItemVerdict.Agree),
                ["items_disagree"] = r.Items.Count(i => i.Verdict == AiItemVerdict.Disagree),
                ["items_unsure"] = r.Items.Count(i => i.Verdict == AiItemVerdict.Unsure),
            };
            await db.AuditAsync(c, tx, clock, "ai.analysis.reviewed", "ai_analysis", review.AnalysisId, review.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<AiQueueItem>> QueueAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<AiQueueItem>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT f.id, f.display_key, f.title, f.reported_severity, v.status, h.label, h.created_at,
                  (SELECT pri.rank FROM priority_ranking_items pri JOIN priority_rankings pr ON pr.id = pri.ranking_id
                   WHERE pri.finding_id = f.id AND pr.id = (SELECT id FROM priority_rankings WHERE project_id = f.project_id ORDER BY created_at DESC, id DESC LIMIT 1)) AS prank
                FROM findings f
                JOIN v_finding_current_validation v ON v.finding_id = f.id
                LEFT JOIN v_finding_latest_hypothesis h ON h.finding_id = f.id
                WHERE f.project_id = $p AND v.status IN ('not_validated','under_review','needs_more_evidence')
                ORDER BY prank IS NULL, prank,
                  CASE f.reported_severity WHEN 'critical' THEN 0 WHEN 'high' THEN 1 WHEN 'medium' THEN 2 WHEN 'low' THEN 3 ELSE 4 END, f.display_key
                LIMIT 500
                """).With("$p", projectId);
            return await cmd.ReadAllAsync(r => new AiQueueItem(r.GetString(0), r.GetString(1), r.GetString(2), DbValues.ParseEnum<Severity>(r.GetString(3)),
                DbValues.ParseEnum<ValidationStatus>(r.GetString(4)), r.IsDBNull(5) ? null : DbValues.ParseEnum<HypothesisLabel>(r.GetString(5)),
                r.IsDBNull(6) ? null : DbValues.ParseTime(r.GetString(6)), r.IsDBNull(7) ? null : (int)r.GetInt64(7)), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IReadOnlyList<PriorityFacts>> PriorityFactsAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync<IReadOnlyList<PriorityFacts>>(async c =>
        {
            await using var cmd = c.Command("""
                SELECT f.id, f.reported_severity, f.reported_confidence,
                  (SELECT count(DISTINCT r.tool_name) FROM finding_raw_results fr JOIN raw_results r ON r.id = fr.raw_result_id
                   WHERE fr.finding_id = f.id AND fr.unlinked_at IS NULL),
                  v.status, h.label, a.criticality,
                  (SELECT max(vi.kev_listed) FROM cve_mappings cm JOIN vulnerability_intel vi ON vi.vuln_ref_id = cm.vuln_ref_id WHERE cm.finding_id = f.id),
                  (SELECT max(vi.epss_score) FROM cve_mappings cm JOIN vulnerability_intel vi ON vi.vuln_ref_id = cm.vuln_ref_id WHERE cm.finding_id = f.id)
                FROM findings f
                JOIN v_finding_current_validation v ON v.finding_id = f.id
                LEFT JOIN v_finding_latest_hypothesis h ON h.finding_id = f.id
                LEFT JOIN assets a ON a.id = f.asset_id
                WHERE f.project_id = $p
                """).With("$p", projectId);
            return await cmd.ReadAllAsync(r => new PriorityFacts(r.GetString(0), DbValues.ParseEnum<Severity>(r.GetString(1)), r.GetNullableString(2),
                (int)r.GetInt64(3), DbValues.ParseEnum<ValidationStatus>(r.GetString(4)), r.IsDBNull(5) ? null : DbValues.ParseEnum<HypothesisLabel>(r.GetString(5)),
                r.IsDBNull(6) ? null : (int)r.GetInt64(6), r.IsDBNull(7) ? null : r.GetInt64(7) == 1, r.IsDBNull(8) ? null : r.GetDouble(8)), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task SavePriorityRankingAsync(NewPriorityRanking k, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(k);
        return db.WriteAsync(async (c, tx) =>
        {
            await using (var cmd = c.Command("""
                INSERT INTO priority_rankings (id, project_id, method, method_version, weighting, weights_json, criteria_json, missing_strategy,
                  use_ai_hypothesis, sensitivity_json, excluded_json, item_count, engine_version, created_by, created_at)
                VALUES ($id, $p, $m, $mv, $w, $wj, $cj, $ms, $ai, $sj, $ej, $n, $ev, $u, $t)
                """, tx).With("$id", k.Id).With("$p", k.ProjectId).With("$m", PrioritizationService.Method(k.Method)).With("$mv", k.MethodVersion)
                .With("$w", k.Weighting.ToString().ToLowerInvariant()).With("$wj", k.WeightsJson).With("$cj", k.CriteriaJson).With("$ms", k.MissingStrategy)
                .With("$ai", k.UseAiHypothesis ? 1 : 0).With("$sj", k.SensitivityJson).With("$ej", k.ExcludedJson).With("$n", k.Items.Count)
                .With("$ev", k.EngineVersion).With("$u", Operator()).With("$t", DbValues.Time(k.CreatedAt)))
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            foreach (var i in k.Items)
            {
                await using var ins = c.Command("""
                    INSERT INTO priority_ranking_items (ranking_id, finding_id, rank, score, technical_severity, components_json, why_json)
                    VALUES ($r, $f, $rank, $s, $ts, $cj, $wj)
                    """, tx).With("$r", k.Id).With("$f", i.FindingId).With("$rank", i.Rank).With("$s", i.Score).With("$ts", i.TechnicalSeverity)
                    .With("$cj", i.ComponentsJson).With("$wj", i.WhyJson);
                await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            var details = new JsonObject { ["method"] = PrioritizationService.Method(k.Method), ["weighting"] = k.Weighting.ToString().ToLowerInvariant(), ["items"] = k.Items.Count, ["use_ai_hypothesis"] = k.UseAiHypothesis };
            await db.AuditAsync(c, tx, clock, "priority.ranked", "priority_ranking", k.Id, k.ProjectId, details.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<PriorityRankingView?> LatestPriorityRankingAsync(string projectId, CancellationToken cancellationToken = default) =>
        db.ReadAsync(async c =>
        {
            await using var head = c.Command("""
                SELECT id, method, method_version, weighting, weights_json, criteria_json, use_ai_hypothesis, sensitivity_json, excluded_json, created_at
                FROM priority_rankings WHERE project_id = $p ORDER BY created_at DESC, id DESC LIMIT 1
                """).With("$p", projectId);
            var row = (await head.ReadAllAsync(r => (Id: r.GetString(0), Method: r.GetString(1), Version: r.GetString(2), Weighting: r.GetString(3), Weights: r.GetString(4),
                Criteria: r.GetString(5), Ai: r.GetInt64(6) == 1, Sens: r.GetNullableString(7), Excluded: r.GetString(8), At: r.GetString(9)), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (row.Id is null)
            {
                return null;
            }
            await using var items = c.Command("""
                SELECT i.finding_id, f.display_key, f.title, i.rank, i.score, i.technical_severity, f.reported_severity, i.components_json, i.why_json
                FROM priority_ranking_items i JOIN findings f ON f.id = i.finding_id WHERE i.ranking_id = $r ORDER BY i.rank
                """).With("$r", row.Id);
            var list = await items.ReadAllAsync(r => new PriorityItemView(r.GetString(0), r.GetString(1), r.GetString(2), (int)r.GetInt64(3), r.GetDouble(4),
                r.IsDBNull(5) ? null : r.GetDouble(5), DbValues.ParseEnum<Severity>(r.GetString(6)), JsonNode.Parse(r.GetString(7)) as JsonArray ?? [],
                JsonNode.Parse(r.GetString(8)) as JsonObject ?? []), cancellationToken).ConfigureAwait(false);
            var method = row.Method switch { "topsis" => PriorityMethod.Topsis, "prio_v1" => PriorityMethod.PrioV1, _ => PriorityMethod.SeverityOnly };
            var weighting = Enum.Parse<PriorityWeighting>(row.Weighting, ignoreCase: true);
            return new PriorityRankingView(row.Id, projectId, method, row.Version, weighting, JsonNode.Parse(row.Weights) as JsonObject ?? [],
                JsonNode.Parse(row.Criteria) as JsonObject ?? [], row.Ai, row.Sens is null ? null : JsonNode.Parse(row.Sens) as JsonObject,
                JsonNode.Parse(row.Excluded) as JsonArray ?? [], DbValues.ParseTime(row.At), list);
        }, cancellationToken);

    public Task AuditAsync(string action, string objectType, string objectId, string? projectId, string detailsJson, CancellationToken cancellationToken = default) =>
        db.WriteAsync((c, tx) => db.AuditAsync(c, tx, clock, action, objectType, objectId, projectId, detailsJson, cancellationToken), cancellationToken);

    // ---------------------------------------------------------------- internal

    private sealed record AnalysisRow(string Id, string? FindingId, string? AssessmentId, string Kind, string Status, string? Label, string? Error,
        string? Output, string? Grounding, string? Usage, string Model, string Provider, string Locality, bool DataLeft, string? PromptVersion,
        string? Kb, int Version, string CreatedAt);

    private static AnalysisRow MapAnalysis(SqliteDataReader r) => new(r.GetString(0), r.GetNullableString(1), r.GetNullableString(2), r.GetString(3), r.GetString(4),
        r.GetNullableString(5), r.GetNullableString(6), r.GetNullableString(7), r.GetNullableString(8), r.GetNullableString(9), r.GetString(10), r.GetString(11),
        r.GetString(12), r.GetInt64(13) == 1, r.GetNullableString(14), r.GetNullableString(15), (int)r.GetInt64(16), r.GetString(17));

    private static async Task<AiAnalysisView> CompleteAsync(SqliteConnection c, AnalysisRow row, CancellationToken cancellationToken)
    {
        await using var refs = c.Command("""
            SELECT ref_id, chunk_id, source_id, source_version, title, section, uri, license, score, cited
            FROM ai_analysis_references WHERE analysis_id = $a ORDER BY CAST(substr(ref_id, 2) AS INTEGER)
            """).With("$a", row.Id);
        var references = await refs.ReadAllAsync(r => new AiReferenceView(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
            r.GetString(5), r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetDouble(8), r.GetInt64(9) == 1), cancellationToken).ConfigureAwait(false);
        await using var reviews = c.Command("SELECT id, verdict, note, reviewed_at FROM ai_analysis_reviews WHERE analysis_id = $a ORDER BY reviewed_at DESC").With("$a", row.Id);
        var heads = await reviews.ReadAllAsync(r => (Id: r.GetString(0), Verdict: r.GetString(1), Note: r.GetString(2), At: r.GetString(3)), cancellationToken).ConfigureAwait(false);
        var reviewViews = new List<AiReviewView>(heads.Count);
        foreach (var h in heads)
        {
            await using var items = c.Command("SELECT item_path, verdict, note FROM ai_review_items WHERE review_id = $r ORDER BY item_path").With("$r", h.Id);
            var itemViews = await items.ReadAllAsync(r => new AiReviewItemView(r.GetString(0), Enum.Parse<AiItemVerdict>(r.GetString(1), ignoreCase: true), r.GetNullableString(2)), cancellationToken).ConfigureAwait(false);
            reviewViews.Add(new AiReviewView(h.Id, ParseVerdict(h.Verdict), h.Note, DbValues.ParseTime(h.At), itemViews));
        }
        return new AiAnalysisView(row.Id, row.FindingId, row.AssessmentId, row.Kind, row.Status, row.Label is null ? null : DbValues.ParseEnum<HypothesisLabel>(row.Label),
            row.Error, row.Output is null ? null : JsonNode.Parse(row.Output) as JsonObject, row.Grounding is null ? null : JsonNode.Parse(row.Grounding) as JsonObject,
            row.Usage is null ? null : JsonNode.Parse(row.Usage) as JsonArray, row.Model, row.Provider, row.Locality == "local" ? AiLocality.Local : AiLocality.Remote,
            row.DataLeft, row.PromptVersion, row.Kb, row.Version, DbValues.ParseTime(row.CreatedAt), references, reviewViews);
    }

    private static string Verdict(AiReviewVerdict v) => v switch
    {
        AiReviewVerdict.Accepted => "accepted",
        AiReviewVerdict.Rejected => "rejected",
        _ => "needs_revision",
    };

    private static AiReviewVerdict ParseVerdict(string v) => v switch
    {
        "accepted" => AiReviewVerdict.Accepted,
        "rejected" => AiReviewVerdict.Rejected,
        _ => AiReviewVerdict.NeedsRevision,
    };

    private string? Operator() => db.OperatorUserId.Length == 0 ? null : db.OperatorUserId;

    private static string? Clip(string? text, int max) => text is null || text.Length <= max ? text : text[..max];
}

/// <summary>
/// Penyimpan rahasia sesi: kredensial penyedia jarak jauh hanya di memori proses dan hilang saat aplikasi ditutup.
/// Tidak pernah ditulis ke disk. Penyimpanan di keychain OS (ADR-0015) belum diimplementasikan.
/// </summary>
public sealed class SessionSecretStore : Application.Engine.ISecretStore
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    public Task<string?> GetAsync(string key) => Task.FromResult(_values.TryGetValue(key, out var v) ? v : null);

    public Task SetAsync(string key, string value)
    {
        _values[key] = value;
        return Task.CompletedTask;
    }

    public bool Remove(string key) => _values.TryRemove(key, out _);
}
