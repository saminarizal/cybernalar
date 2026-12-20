using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Domain.Ai;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Scopes;
using CyberNalar.Infrastructure.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// Lintas bahasa: layanan AI .NET → engine Python sungguhan (kontrak 1.2, grounding, basis pengetahuan, TOPSIS)
/// → SQLite. Model diganti server HTTP pengganti di 127.0.0.1 yang meniru API Ollama; yang diuji adalah alur dan
/// aturan, bukan mutu model. Dijalankan bila CYBERNALAR_ENGINE_PYTHON dan CYBERNALAR_ENGINE_DIR di-set (CI).
/// </summary>
public sealed class RealEngineAiTests
{
    [Fact]
    public async Task Analysis_knowledge_base_and_prioritization_through_the_python_engine()
    {
        var python = Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_PYTHON");
        var dir = Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(python) || string.IsNullOrWhiteSpace(dir), "CYBERNALAR_ENGINE_PYTHON / CYBERNALAR_ENGINE_DIR not set");
        var options = new EngineLaunchOptions(python!, ["-m", "app.main", "--log-level", "warning"], dir!, Path.Combine(Path.GetTempPath(), "cybernalar-ai-" + Guid.NewGuid().ToString("N")));
        using var model = new FakeOllama();
        await using var ws = await TestWorkspace.CreateAsync(configure: s =>
        {
            s.AddSingleton<IEngineHost>(_ => new EngineProcessManager(() => options));
            s.AddSingleton<IEngineClient>(sp => new EngineHttpClient(sp.GetRequiredService<IEngineHost>()));
        });
        var project = await ws.CreateProjectAsync("E2E AI", AssessmentType.Sast);
        var auth = (await ws.Get<IAuthorizationRepository>().ListByProjectAsync(project.Id)).Single();
        var repo = (await ws.Get<IAssetRepository>().ListByProjectAsync(project.Id)).Single();
        var rule = await ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, null, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        var assessment = await ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST", AssessmentDomain.Sast, null, false, [rule.Id]));
        var bandit = Path.Combine(RepoRoot(), "engines", "security", "tests", "fixtures", "bandit", "bandit.json");
        await ws.Get<ImportService>().ImportAsync(new ImportCommand(assessment.Id, repo.Id, bandit));
        var sqli = (await ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = project.Id, Limit = 100 })).Items.First(i => i.Cwe.Contains("CWE-89", StringComparison.Ordinal));

        var ai = ws.Get<AiAnalysisService>();
        var settings = new AiProviderSettings(AiLocalityRule.Ollama, model.BaseUrl, "fake-model:1b", null, 4096, null, 60);
        await ai.SaveSettingsAsync(settings, null);
        var connection = await ai.TestConnectionAsync(settings);
        Assert.True(connection.Reachable && connection.ModelAvailable, connection.Error);
        Assert.Equal(AiLocality.Local, connection.Locality);

        // Tanpa basis pengetahuan: rujukan R1 yang dikutip model tidak ada, sehingga ditandai oleh grounding engine.
        var first = await ai.AnalyzeFindingAsync(sqli.Id);
        Assert.Equal(("completed", HypothesisLabel.LikelyTruePositive), (first.Status, first.Label));
        Assert.Empty(first.References);
        Assert.True(first.Grounding!["citation_validity"]!.GetValue<double>() < 1.0);
        var sent = model.ChatRequests.Last();
        Assert.Contains("<<<UNTRUSTED-", sent, StringComparison.Ordinal);
        Assert.Contains("B608", sent, StringComparison.Ordinal);

        // Dokumen pengguna berlisensi masuk basis pengetahuan, dapat dicari, dan dikutip sebagai rujukan berversi.
        var doc = Path.Combine(ws.DataRoot, "catatan.md");
        await File.WriteAllTextAsync(doc, "# Catatan Uji Parameterisasi\n\nGunakan parameterized query untuk mencegah SQL injection (CWE-89).");
        var kb = ws.Get<KnowledgeBaseService>();
        await kb.ImportFileAsync("user-document", doc, "Catatan Uji Parameterisasi", "CC BY 4.0");
        var hits = await kb.SearchAsync("SQL injection parameterized query");
        Assert.Equal("user-catatan-uji-parameterisasi", hits[0].SourceId);
        var catalog = await kb.CatalogAsync();
        Assert.Contains(catalog.Sources, s => s.SourceId == "mitre-cwe" && s.ActiveVersion is null);
        Assert.Contains(catalog.Sources, s => s.SourceId == "user-catatan-uji-parameterisasi" && s.License == "CC BY 4.0" && s.ActiveVersion is not null);

        var second = await ai.AnalyzeFindingAsync(sqli.Id);
        Assert.Equal(2, second.VersionNo);
        var reference = Assert.Single(second.References, r => r.Cited);
        Assert.Equal(("user-catatan-uji-parameterisasi", "CC BY 4.0"), (reference.SourceId, reference.License));
        Assert.Equal(1.0, second.Grounding!["citation_validity"]!.GetValue<double>());

        // Prioritas: TOPSIS dihitung engine, severity teknis terpisah, sensitivitas tersimpan.
        var ranking = await ws.Get<PrioritizationService>().RankAsync(project.Id);
        Assert.Equal(12, ranking.Items.Count);
        Assert.Equal(Enumerable.Range(1, 12), ranking.Items.Select(i => i.Rank));
        Assert.All(ranking.Items, i => Assert.NotNull(i.TechnicalSeverity));
        Assert.NotNull(ranking.Sensitivity);
        Assert.Equal("topsis-v1", ranking.MethodVersion);
        var queue = await ai.QueueAsync(project.Id);
        Assert.Equal(ranking.Items[0].FindingId, queue[0].FindingId);
    }

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "CyberNalar.slnx")))
        {
            d = d.Parent;
        }
        return d?.FullName ?? throw new DirectoryNotFoundException("akar repositori");
    }

    /// <summary>Server HTTP minimal yang meniru /api/tags dan /api/chat Ollama. Hanya untuk uji.</summary>
    private sealed class FakeOllama : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();

        public FakeOllama()
        {
            _listener.Start();
            BaseUrl = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
            _ = Task.Run(LoopAsync);
        }

        public string BaseUrl { get; }
        public List<string> ChatRequests { get; } = [];

        private async Task LoopAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                _ = Task.Run(() => HandleAsync(client));
            }
        }

        private async Task HandleAsync(TcpClient client)
        {
            using var _ = client;
            var stream = client.GetStream();
            var buffer = new byte[1 << 20];
            var total = 0;
            int headerEnd;
            while ((headerEnd = IndexOf(buffer, total)) < 0)
            {
                total += await stream.ReadAsync(buffer.AsMemory(total)).ConfigureAwait(false);
            }
            var head = Encoding.ASCII.GetString(buffer, 0, headerEnd);
            var length = head.Split("\r\n").Where(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Select(l => int.Parse(l[15..].Trim(), System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
            while (total < headerEnd + 4 + length)
            {
                total += await stream.ReadAsync(buffer.AsMemory(total)).ConfigureAwait(false);
            }
            var body = Encoding.UTF8.GetString(buffer, headerEnd + 4, length);
            var path = head.Split(' ')[1];
            string json;
            if (path.StartsWith("/api/tags", StringComparison.Ordinal))
            {
                json = """{"models":[{"name":"fake-model:1b","size":1000,"digest":"abc","details":{"family":"uji"}}]}""";
            }
            else if (path.StartsWith("/api/ps", StringComparison.Ordinal))
            {
                json = """{"models":[]}""";
            }
            else
            {
                lock (ChatRequests)
                {
                    ChatRequests.Add(body);
                }
                var content = new JsonObject
                {
                    ["summary"] = "String SQL disusun dengan format.",
                    ["observed_evidence"] = new JsonArray(new JsonObject { ["evidence_id"] = "E1", ["statement"] = "Bandit B608 possible SQL injection string query construction" }),
                    ["inferences"] = new JsonArray(new JsonObject { ["statement"] = "Nilai mungkin berasal dari pengguna.", ["confidence"] = "medium", ["based_on"] = new JsonArray("E1") }),
                    ["assessment"] = new JsonObject { ["hypothesis"] = "likely_true_positive", ["rationale"] = "Tidak ada parameterisasi.", ["based_on"] = new JsonArray("E1") },
                    ["remediation"] = new JsonArray(new JsonObject { ["step"] = "Gunakan parameterized query.", ["based_on"] = new JsonArray("R1") }),
                    ["references_used"] = new JsonArray("R1"),
                    ["missing_information"] = new JsonArray("Asal nilai masukan."),
                    ["limitations"] = new JsonArray("Model pengganti uji."),
                }.ToJsonString();
                json = new JsonObject
                {
                    ["model"] = "fake-model:1b",
                    ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content },
                    ["prompt_eval_count"] = 100, ["eval_count"] = 50, ["total_duration"] = 1_000_000, ["eval_duration"] = 500_000,
                }.ToJsonString();
            }
            var payload = Encoding.UTF8.GetBytes(json);
            var response = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(response).ConfigureAwait(false);
            await stream.WriteAsync(payload).ConfigureAwait(false);
        }

        private static int IndexOf(byte[] buffer, int count)
        {
            for (var i = 3; i < count; i++)
            {
                if (buffer[i - 3] == '\r' && buffer[i - 2] == '\n' && buffer[i - 1] == '\r' && buffer[i] == '\n')
                {
                    return i - 3;
                }
            }
            return -1;
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _stop.Dispose();
        }
    }
}
