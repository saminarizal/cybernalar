using System.Text.Json;
using CyberNalar.Application.Engine;
using CyberNalar.Application.Imports;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Scopes;
using CyberNalar.Tests.Infrastructure;

namespace CyberNalar.Tests.Application;

/// <summary>Logika rencana impor murni atas keluaran engine nyata yang direkam.</summary>
public class ImportPlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private static ImportParseResult Load(string name) =>
        JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(ReplayEngine.FixtureDirectory, name)), EngineImportJsonContext.Default.ImportParseResult)!;

    private static ScopeRule Rule(ScopeRuleType type, ScopePatternKind kind, string pattern, string? assetId = null) =>
        ScopeRule.Create("p", "auth", assetId, type, kind, pattern, null, Now);

    [Fact]
    public void Recorded_engine_output_deserialises_with_contract_fields()
    {
        var bandit = Load("bandit.result.json");
        Assert.Equal(("bandit-json", "L3", true), (bandit.Source.DetectedFormat, bandit.Source.SupportLevel, bandit.Source.Sha256Verified));
        Assert.Equal(12, bandit.RawResults.Count);
        var pwd = bandit.RawResults.Single(r => r.RuleId == "B105");
        Assert.True(pwd.SecretMasked);
        Assert.DoesNotContain("hunter2", pwd.RawJson.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Scope_decision_per_result_and_candidates_keep_only_in_scope_members()
    {
        var asset = Asset.Create("p", AssetType.SourceRepository, "repo", "git.example/repo", null, null, Now);
        var plan = ImportPlanner.Plan(Load("bandit.result.json"), asset,
            [Rule(ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**"), Rule(ScopeRuleType.Exclude, ScopePatternKind.PathGlob, "src/reports.py")]);
        Assert.Equal((8, 4), (plan.InScopeCount, plan.QuarantinedCount));
        Assert.All(plan.RawResults.Where(r => r.Raw.Location?.Uri == "src/reports.py"), r => Assert.Equal(ScopeOutcome.Excluded, r.Scope));
        Assert.Equal(8, plan.Findings.Count);
    }

    [Fact]
    public void No_matching_include_rule_quarantines_everything()
    {
        var asset = Asset.Create("p", AssetType.SourceRepository, "repo", "git.example/repo", null, null, Now);
        var plan = ImportPlanner.Plan(Load("semgrep.result.json"), asset, [Rule(ScopeRuleType.Include, ScopePatternKind.PathGlob, "lib/**")]);
        Assert.Equal(0, plan.InScopeCount);
        Assert.Empty(plan.Findings);
        Assert.All(plan.RawResults, r => Assert.Equal(ScopeOutcome.OutOfScopeQuarantined, r.Scope));
    }

    [Fact]
    public void Rules_bound_to_another_asset_do_not_apply()
    {
        var asset = Asset.Create("p", AssetType.SourceRepository, "repo", "git.example/repo", null, null, Now);
        var plan = ImportPlanner.Plan(Load("semgrep.result.json"), asset, [Rule(ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**", "other-asset")]);
        Assert.Equal(0, plan.InScopeCount);
    }

    [Fact]
    public void Package_rules_match_purl_and_url_rules_match_web_results()
    {
        var repo = Asset.Create("p", AssetType.SourceRepository, "repo", "git.example/repo", null, null, Now);
        var sca = ImportPlanner.Plan(Load("trivy.result.json"), repo, [Rule(ScopeRuleType.Include, ScopePatternKind.Package, "pkg:pypi/django")]);
        Assert.True(sca.InScopeCount > 0);
        Assert.All(sca.RawResults.Where(r => r.Scope == ScopeOutcome.InScope), r => Assert.Equal("Django", r.Raw.Package!.Name));

        var web = Asset.Create("p", AssetType.WebApplication, "web", "http://127.0.0.1:8765/", null, null, Now);
        var dast = ImportPlanner.Plan(Load("zap.result.json"), web, [Rule(ScopeRuleType.Include, ScopePatternKind.Host, "127.0.0.1")]);
        Assert.Equal(40, dast.InScopeCount);
        Assert.All(dast.Findings, f => Assert.Equal(FindingType.Web, f.Type));
    }

    [Fact]
    public void Fingerprints_are_scoped_to_the_asset()
    {
        var a = Asset.Create("p", AssetType.SourceRepository, "a", "git.example/a", null, null, Now);
        var b = Asset.Create("p", AssetType.SourceRepository, "b", "git.example/b", null, null, Now);
        var rules = new[] { Rule(ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**") };
        var pa = ImportPlanner.Plan(Load("semgrep.result.json"), a, rules).Findings.Select(f => f.Fingerprint).ToHashSet();
        var pb = ImportPlanner.Plan(Load("semgrep.result.json"), b, rules).Findings.Select(f => f.Fingerprint).ToHashSet();
        Assert.Empty(pa.Intersect(pb));
        Assert.All(pa, fp => Assert.Equal(64, fp.Length));
    }

    [Fact]
    public void Desktop_artifact_assets_type_findings_as_artifact_findings()
    {
        var sha = new string('a', 64);
        var artifact = Asset.Create("p", AssetType.DesktopArtifact, "kasir", "KasirSetup-2.4.msi", sha, null, Now);
        var plan = ImportPlanner.Plan(Load("trivy.result.json"), artifact, [Rule(ScopeRuleType.Include, ScopePatternKind.ArtifactHash, sha)]);
        Assert.Equal(97, plan.InScopeCount);
        Assert.All(plan.Findings, f => Assert.Equal(FindingType.DesktopArtifact, f.Type));
    }

    [Theory]
    [InlineData("PyPI", "Django", "pkg:pypi/django")]
    [InlineData("PyPI", "Ruamel_Yaml.clib", "pkg:pypi/ruamel-yaml-clib")]
    [InlineData("npm", "@babel/core", "pkg:npm/@babel/core")]
    [InlineData("NuGet", "Newtonsoft.Json", "pkg:nuget/Newtonsoft.Json")]
    [InlineData(null, "x", null)]
    public void Purl_mapping(string? ecosystem, string name, string? expected) =>
        Assert.Equal(expected, ImportPlanner.Purl(new PackageDto(ecosystem, name, "1.0", null, null)));
}
