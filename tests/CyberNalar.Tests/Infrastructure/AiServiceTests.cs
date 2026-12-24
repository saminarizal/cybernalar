using System.Text.Json.Nodes;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Domain;
using CyberNalar.Domain.Ai;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Scopes;

using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Layanan AI .NET dengan SQLite sungguhan. Engine diganti <see cref="ReplayEngine"/> yang menjawab dengan rekaman
/// berbentuk kontrak 1.2 yang disusun uji; mutu model tidak diuji di sini (lihat RealEngineAiTests dan lab).
/// </summary>
public sealed class AiServiceTests : IAsyncLifetime
{
    private readonly ReplayEngine _engine = new();
    private TestWorkspace _ws = null!;
    private Project _project = null!;
    private FindingListItem _sqli = null!;
    private int _jobs;

    public async ValueTask InitializeAsync()
    {
        _ws = await TestWorkspace.CreateAsync(configure: s =>
        {
            s.AddSingleton<IEngineHost>(_engine);
            s.AddSingleton<IEngineClient>(_engine);
        });
        _project = await _ws.CreateProjectAsync("Inventaris", AssessmentType.Sast);
        var auth = (await _ws.Get<IAuthorizationRepository>().ListByProjectAsync(_project.Id)).Single();
        var repo = (await _ws.Get<IAssetRepository>().ListByProjectAsync(_project.Id)).Single();
        var rule = await _ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(_project.Id, auth.Id, null, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        var assessment = await _ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(_project.Id, "SAST", AssessmentDomain.Sast, null, false, [rule.Id]));
        await _ws.Get<ImportService>().ImportAsync(new ImportCommand(assessment.Id, repo.Id, _engine.Register("bandit.result.json", "bandit.json", Path.Combine(_ws.DataRoot, "reports"))));
        var page = await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 });
        _sqli = page.Items.First(i => i.Cwe.Contains("CWE-89", StringComparison.Ordinal));
    }

    public async ValueTask DisposeAsync() => await _ws.DisposeAsync();

    /// <summary>Jawaban job berbentuk rekaman engine (aiAnalysisRecord) untuk setiap temuan di payload.</summary>
    private void RespondWith(string hypothesis, bool grounded, bool remote = false)
    {
        _engine.JsonResponder = (method, path, body, _) =>
        {
            Assert.Equal("v1/jobs", path);
            Assert.Equal(HttpMethod.Post, method);
            Assert.Equal("1.2", body!["contract"]!.GetValue<string>());
            var finding = (JsonObject)body["payload"]!["findings"]![0]!;
            var record = new JsonObject
            {
                ["label"] = "AI analysis: hypothesis and narrative, not a validation decision",
                ["task"] = "finding_analysis",
                ["status"] = "completed",
                ["subject"] = new JsonObject { ["finding_id"] = finding["finding_id"]!.GetValue<string>() },
                ["output"] = new JsonObject
                {
                    ["summary"] = "Query dibangun dengan format string.",
                    ["observed_evidence"] = new JsonArray(new JsonObject { ["evidence_id"] = "E1", ["statement"] = "B608 melaporkan query string", ["support_ratio"] = 0.6 }),
                    ["inferences"] = new JsonArray(),
                    ["assessment"] = new JsonObject { ["hypothesis"] = hypothesis, ["rationale"] = "r", ["based_on"] = grounded ? new JsonArray("E1") : new JsonArray(), ["grounded"] = grounded },
                    ["remediation"] = new JsonArray(new JsonObject { ["step"] = "Pakai parameter.", ["based_on"] = new JsonArray("R1"), ["referenced"] = true }),
                    ["references_used"] = new JsonArray("R1"),
                    ["missing_information"] = new JsonArray("Asal nilai id."),
                    ["limitations"] = new JsonArray("Hanya potongan kode."),
                },
                ["grounding"] = new JsonObject { ["citation_validity"] = 0.75, ["metrics"] = new JsonObject() },
                ["references"] = new JsonArray(new JsonObject
                {
                    ["id"] = "R1", ["chunk_id"] = "owasp-cheatsheets@b719b7ef2f74#aa", ["source_id"] = "owasp-cheatsheets", ["version"] = "b719b7ef2f74",
                    ["title"] = "SQL Injection Prevention Cheat Sheet", ["section"] = "Defense", ["uri"] = "https://cheatsheetseries.owasp.org/cheatsheets/SQL_Injection_Prevention_Cheat_Sheet.html",
                    ["license"] = "CC BY-SA 4.0", ["cwe_ids"] = new JsonArray(89), ["score"] = 0.03, ["cited"] = true,
                }),
                ["evidence_manifest"] = new JsonArray(),
                ["provider"] = new JsonObject { ["kind"] = "ollama", ["model"] = "qwen3:4b", ["locality"] = remote ? "remote" : "local" },
                ["prompt"] = new JsonObject { ["version"] = "cn-ai-2026.12.1", ["sha256"] = new string('a', 64) },
                ["input_fingerprint"] = new string('b', 64),
                ["kb_snapshot_id"] = "da99ca32749a9709",
                ["retrieval"] = new JsonObject { ["enabled"] = true },
                ["seed"] = 7, ["temperature"] = 0.0, ["attempts"] = 1,
                ["usage"] = new JsonArray(new JsonObject { ["total_ms"] = 900.0, ["output_tokens"] = 120 }),
                ["data_left_device"] = remote, ["redactions_applied"] = new JsonArray(), ["engine_version"] = "0.3.0", ["created_at"] = "2026-12-20T00:00:00Z",
            };
            _jobs++;
            return new JsonObject
            {
                ["contract"] = "1.2", ["job_id"] = body["job_id"]!.GetValue<string>(), ["status"] = "succeeded",
                ["result"] = new JsonObject { ["analyses"] = new JsonArray(record) },
            };
        };
    }

    [Fact]
    public async Task Finding_analysis_is_versioned_with_references_and_never_changes_validation()
    {
        RespondWith("likely_false_positive", grounded: true);
        var service = _ws.Get<AiAnalysisService>();
        var first = await service.AnalyzeFindingAsync(_sqli.Id);
        Assert.Equal((HypothesisLabel.LikelyFalsePositive, 1, "completed"), (first.Label, first.VersionNo, first.Status));
        var reference = Assert.Single(first.References);
        Assert.Equal(("owasp-cheatsheets", "b719b7ef2f74", "CC BY-SA 4.0", true), (reference.SourceId, reference.SourceVersion, reference.License, reference.Cited));

        // Payload membawa bukti hasil mentah alat; penyedia lokal tidak menerima kredensial.
        var call = _engine.JsonCalls.Last();
        Assert.Null(call.Credential);
        var payload = call.Body!["payload"]!;
        Assert.Equal("ollama", payload["provider"]!["kind"]!.GetValue<string>());
        Assert.Contains("B608", payload["findings"]![0]!["evidence"]![0]!["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(payload["consent"]);

        var second = await service.AnalyzeFindingAsync(_sqli.Id);
        Assert.Equal(2, second.VersionNo);
        var history = await service.HistoryAsync(_sqli.Id);
        Assert.Equal([2, 1], history.Select(h => h.VersionNo).ToArray());

        var item = (await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 })).Items.Single(i => i.Id == _sqli.Id);
        Assert.Equal(HypothesisLabel.LikelyFalsePositive, item.Hypothesis);
        Assert.Equal(ValidationStatus.NotValidated, item.Validation);
        Assert.Equal(2, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'ai.analysis.created'"));
    }

    [Fact]
    public async Task Ungrounded_hypothesis_is_stored_without_label()
    {
        RespondWith("likely_true_positive", grounded: false);
        var analysis = await _ws.Get<AiAnalysisService>().AnalyzeFindingAsync(_sqli.Id);
        Assert.Null(analysis.Label);
        Assert.Equal("likely_true_positive", analysis.Output!["assessment"]!["hypothesis"]!.GetValue<string>());
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM ai_analyses WHERE explanation_method <> 'none'"));
    }

    [Fact]
    public async Task Remote_provider_needs_online_workspace_consent_and_gets_credential_only_as_header()
    {
        var service = _ws.Get<AiAnalysisService>();
        var remote = new AiProviderSettings(AiLocalityRule.NineRouter, "http://127.0.0.1:20128/v1", "CiteNalar", null);
        await service.SaveSettingsAsync(remote, "rahasia-9router");
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM application_settings WHERE value_json LIKE '%rahasia%'"));
        Assert.Equal(0, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE details_json LIKE '%rahasia%'"));

        var manager = _ws.Get<IWorkspaceManager>();
        await manager.UpdateAsync(manager.Current!.WithOfflineMode(true));
        var offline = await Assert.ThrowsAsync<DomainRuleException>(() => service.AnalyzeFindingAsync(_sqli.Id));
        Assert.Contains("offline mode", offline.Message, StringComparison.Ordinal);
        await manager.UpdateAsync(manager.Current!.WithOfflineMode(false));

        var noConsent = await Assert.ThrowsAsync<DomainRuleException>(() => service.AnalyzeFindingAsync(_sqli.Id));
        Assert.Contains("consent", noConsent.Message, StringComparison.Ordinal);
        Assert.Empty(_engine.JsonCalls);

        var consent = await service.GrantConsentAsync(_project.Id, remote, 7, "strict", ["finding_metadata", "code_snippet"]);
        RespondWith("insufficient_evidence", grounded: true, remote: true);
        var analysis = await service.AnalyzeFindingAsync(_sqli.Id);
        Assert.True(analysis.DataLeftDevice);
        Assert.Equal(AiLocality.Remote, analysis.Locality);
        var call = _engine.JsonCalls.Last();
        Assert.Equal("rahasia-9router", call.Credential);
        Assert.DoesNotContain("rahasia", call.Body!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(consent.Id, call.Body!["payload"]!["consent"]!["consent_id"]!.GetValue<string>());
        Assert.Equal("strict", call.Body!["payload"]!["redaction_profile"]!.GetValue<string>());

        await service.RevokeConsentAsync(_project.Id, consent.Id);
        await Assert.ThrowsAsync<DomainRuleException>(() => service.AnalyzeFindingAsync(_sqli.Id));
    }

    [Fact]
    public async Task Review_is_audited_needs_notes_for_rejection_and_keeps_validation()
    {
        RespondWith("likely_false_positive", grounded: true);
        var service = _ws.Get<AiAnalysisService>();
        var analysis = await service.AnalyzeFindingAsync(_sqli.Id);
        await Assert.ThrowsAsync<DomainRuleException>(() => service.ReviewAsync(analysis.Id, AiReviewVerdict.Rejected, "salah", []));
        await Assert.ThrowsAsync<DomainRuleException>(() => service.ReviewAsync(analysis.Id, AiReviewVerdict.Accepted, null,
            [new AiReviewItem("observed_evidence[0]", AiItemVerdict.Disagree, null)]));
        await service.ReviewAsync(analysis.Id, AiReviewVerdict.Rejected, "Input id berasal dari konstanta, bukan pengguna.",
            [new AiReviewItem("observed_evidence[0]", AiItemVerdict.Agree, null), new AiReviewItem("assessment", AiItemVerdict.Disagree, "Konteks salah.")]);
        var stored = (await service.HistoryAsync(_sqli.Id)).Single();
        var review = Assert.Single(stored.Reviews);
        Assert.Equal((AiReviewVerdict.Rejected, 2), (review.Verdict, review.Items.Count));
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, "SELECT count(*) FROM audit_logs WHERE action = 'ai.analysis.reviewed'"));
        var item = (await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 })).Items.Single(i => i.Id == _sqli.Id);
        Assert.Equal(ValidationStatus.NotValidated, item.Validation);

        // Keputusan analis mencatat analisis AI yang terlihat (studi bias otomasi), statusnya dari analis.
        await _ws.Get<ValidationService>().DecideAsync(new ValidationCommand(_sqli.Id, ValidationStatus.UnderReview, "Sedang diperiksa ulang.", [], AiAnalysisSeenId: analysis.Id));
        Assert.Equal(1, await TestSeed.ScalarAsync(_ws, $"SELECT count(*) FROM validation_decisions WHERE ai_analysis_seen_id = '{analysis.Id}'"));
    }

    [Fact]
    public async Task Queue_orders_by_latest_priority_ranking()
    {
        var facts = await _ws.Get<IAiRepository>().PriorityFactsAsync(_project.Id);
        Assert.Equal(12, facts.Count);
        Assert.All(facts, f => Assert.Equal(1, f.ToolCount));
        var last = facts[^1].FindingId;
        _engine.JsonResponder = (_, path, body, _) =>
        {
            Assert.Equal("v1/prioritize", path);
            var items = new JsonArray();
            var ids = body!["findings"]!.AsArray().Select(f => f!["finding_id"]!.GetValue<string>()).OrderBy(id => id == last ? 0 : 1).ToList();
            for (var i = 0; i < ids.Count; i++)
            {
                items.Add(new JsonObject { ["finding_id"] = ids[i], ["rank"] = i + 1, ["score"] = 1.0 - (i / 100.0), ["technical_severity"] = 5.45, ["components"] = new JsonArray(), ["why"] = new JsonObject() });
            }
            return new JsonObject { ["method"] = "topsis", ["method_version"] = "topsis-v1", ["weights"] = new JsonObject { ["technical_severity"] = 0.5 }, ["criteria"] = new JsonArray("technical_severity"), ["items"] = items, ["excluded"] = new JsonArray() };
        };
        var ranking = await _ws.Get<PrioritizationService>().RankAsync(_project.Id, withSensitivity: false);
        Assert.Equal(12, ranking.Items.Count);
        var queue = await _ws.Get<AiAnalysisService>().QueueAsync(_project.Id);
        Assert.Equal((last, 1), (queue[0].FindingId, queue[0].PriorityRank));

        // DEF-QA-05: daftar temuan menampilkan skor dan peringkat dari peringkat prioritas terakhir.
        var page = await _ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = _project.Id, Limit = 100 });
        var top = page.Items.Single(i => i.Id == last);
        Assert.Equal((1.0, 1, "topsis"), (top.PriorityScore, top.PriorityRank, top.PriorityMethod));
        Assert.All(page.Items, i => Assert.NotNull(i.PriorityScore));
        await Assert.ThrowsAsync<DomainRuleException>(() => _ws.Get<PrioritizationService>().RankAsync(_project.Id, weighting: PriorityWeighting.Ahp));
    }

    [Fact]
    public void Locality_rule_matches_engine()
    {
        Assert.Equal(AiLocality.Local, AiLocalityRule.Classify("ollama", "http://127.0.0.1:11434", "qwen3:4b"));
        Assert.Equal(AiLocality.Local, AiLocalityRule.Classify("ollama", "http://localhost:11434", "qwen3:4b"));
        Assert.Equal(AiLocality.Local, AiLocalityRule.Classify("ollama", "http://[::1]:11434", "qwen3:4b"));
        Assert.Equal(AiLocality.Remote, AiLocalityRule.Classify("ollama", "http://192.168.1.4:11434", "qwen3:4b"));
        Assert.Equal(AiLocality.Remote, AiLocalityRule.Classify("ollama", "http://127.0.0.1:11434", "gpt-oss:120b-cloud"));
        Assert.Equal(AiLocality.Remote, AiLocalityRule.Classify("9router", "http://127.0.0.1:20128/v1", "x"));
        Assert.Equal(AiLocality.Remote, AiLocalityRule.Classify("openai_compatible", "https://api.example.com/v1", "x"));
    }
}
