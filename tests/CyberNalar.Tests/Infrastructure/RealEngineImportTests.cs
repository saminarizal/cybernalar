using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Imports;
using CyberNalar.Domain.Scopes;
using CyberNalar.Infrastructure.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Tests.Infrastructure;

/// <summary>
/// End-to-end lintas bahasa: ImportService → proses engine Python sungguhan → SQLite. Memakai laporan nyata
/// dari engines/security/tests/fixtures. Dijalankan bila CYBERNALAR_ENGINE_PYTHON dan CYBERNALAR_ENGINE_DIR di-set (CI).
/// </summary>
public sealed class RealEngineImportTests
{
    private static EngineLaunchOptions? Options()
    {
        var python = Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_PYTHON");
        var dir = Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_DIR");
        if (string.IsNullOrWhiteSpace(python) || string.IsNullOrWhiteSpace(dir))
        {
            return null;
        }
        return new EngineLaunchOptions(python, ["-m", "app.main", "--log-level", "warning"], dir, Path.Combine(Path.GetTempPath(), "cybernalar-e2e-" + Guid.NewGuid().ToString("N")));
    }

    private static string Fixture(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CyberNalar.slnx")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("akar repositori"), "engines", "security", "tests", "fixtures", relative);
    }

    [Fact]
    public async Task Imports_real_reports_through_the_python_engine()
    {
        var options = Options();
        Assert.SkipWhen(options is null, "CYBERNALAR_ENGINE_PYTHON / CYBERNALAR_ENGINE_DIR not set");
        await using var ws = await TestWorkspace.CreateAsync(configure: s =>
        {
            s.AddSingleton<IEngineHost>(_ => new EngineProcessManager(() => options));
            s.AddSingleton<IEngineClient>(sp => new EngineHttpClient(sp.GetRequiredService<IEngineHost>()));
        });
        var project = await ws.CreateProjectAsync("E2E", AssessmentType.Sast);
        var auth = (await ws.Get<IAuthorizationRepository>().ListByProjectAsync(project.Id)).Single();
        var repo = (await ws.Get<IAssetRepository>().ListByProjectAsync(project.Id)).Single();
        var rule = await ws.Get<ScopeService>().AddAsync(new AddScopeRuleCommand(project.Id, auth.Id, null, ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", null));
        var assessment = await ws.Get<AssessmentService>().CreateAsync(new CreateAssessmentCommand(project.Id, "SAST e2e", AssessmentDomain.Sast, null, false, [rule.Id]));
        var imports = ws.Get<ImportService>();
        var stages = new List<string>();
        var progress = new SynchronousProgress<ImportProgress>(p => stages.Add(p.Stage));

        var bandit = await imports.ImportAsync(new ImportCommand(assessment.Id, repo.Id, Fixture(Path.Combine("bandit", "bandit.json"))), progress);
        Assert.Equal(("bandit-json", "L3", 12, 12), (bandit.DetectedFormat, bandit.SupportLevel, bandit.RawCount, bandit.NewFindingCount));
        var semgrep = await imports.ImportAsync(new ImportCommand(assessment.Id, repo.Id, Fixture(Path.Combine("semgrep", "semgrep.sarif"))));
        Assert.Equal(("sarif-2.1.0", "L2", 3, 2), (semgrep.DetectedFormat, semgrep.SupportLevel, semgrep.NewFindingCount, semgrep.MergedFindingCount));
        Assert.Contains("saving", stages);

        var page = await ws.Get<IFindingQueries>().ListAsync(new FindingQuery { ProjectId = project.Id, Limit = 100 });
        Assert.Equal(15, page.Total);
        var tools = await ws.Get<IEngineClient>().GetToolsAsync(probeVersions: false);
        // 1.4: "managed" bila manifest alat ada (ADR-0025); daftar alat impor tetap tidak menjalankan pemindai.
        Assert.Contains(tools.Orchestration, new[] { "not_available", "managed" });
        Assert.Contains(tools.Formats, f => f.Id == "zap-json");
        // Katalog format .NET harus persis sama dengan registri engine.
        Assert.Equal(
            ImportFormats.All.Select(f => f.Id).Order(StringComparer.Ordinal),
            tools.Formats.Select(f => f.Id).Order(StringComparer.Ordinal));

        // Format 0.2.0 lewat kontrak 1.3: fixture nyata Grype dari vulnlab-portal.
        var grype = await imports.ImportAsync(new ImportCommand(assessment.Id, repo.Id, Fixture(Path.Combine("grype", "grype.json")), ExpectedFormat: "grype-json"));
        Assert.Equal(("grype-json", "L3", 42), (grype.DetectedFormat, grype.SupportLevel, grype.RawCount));
        Assert.Equal("Grype JSON", ImportFormats.Label(grype.DetectedFormat));
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
