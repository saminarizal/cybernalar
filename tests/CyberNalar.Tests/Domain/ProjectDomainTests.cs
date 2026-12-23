using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Audit;
using CyberNalar.Domain.Authorizations;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Scopes;
using CyberNalar.Domain.Workspaces;

namespace CyberNalar.Tests.Domain;

public class ProjectTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Archived_project_rejects_changes()
    {
        var p = Project.Create("Portal Akademik", "Biro TI", null, Now);
        p.Archive(Now.AddDays(1));
        Assert.True(p.IsArchived);
        Assert.Throws<DomainRuleException>(p.EnsureActive);
        Assert.Throws<DomainRuleException>(() => p.UpdateDetails("New", "Biro TI", null, Now.AddDays(2)));
    }

    [Theory]
    [InlineData("", "Biro TI")]
    [InlineData("Portal", "  ")]
    public void Name_and_owner_are_required(string name, string owner) =>
        Assert.Throws<DomainRuleException>(() => Project.Create(name, owner, null, Now));
}

public class AuthorizationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly Until = new(2026, 12, 24);

    private static AssessmentAuthorization Create(params AssessmentType[] types) =>
        AssessmentAuthorization.Create("p", "Kepala Biro TI", From, Until, types, null, null, Now);

    [Fact]
    public void Active_only_inside_window_and_only_for_granted_types()
    {
        var a = Create(AssessmentType.Sast, AssessmentType.Sca);
        Assert.True(a.Allows(AssessmentType.Sast, new DateOnly(2026, 12, 20)));
        Assert.False(a.Allows(AssessmentType.Dast, new DateOnly(2026, 12, 20)));
        Assert.False(a.Allows(AssessmentType.Sast, new DateOnly(2026, 11, 30)));
        Assert.False(a.Allows(AssessmentType.Sast, new DateOnly(2026, 12, 25)));
        Assert.True(a.Allows(AssessmentDomain.Mixed, new DateOnly(2026, 12, 20)));
        Assert.Equal(4, a.DaysRemaining(new DateOnly(2026, 12, 20)));
    }

    [Fact]
    public void Revoked_authorization_allows_nothing()
    {
        var a = Create(AssessmentType.Sast);
        a.Revoke(Now);
        Assert.False(a.IsActiveOn(new DateOnly(2026, 12, 20)));
    }

    [Fact]
    public void Requires_types_and_ordered_dates()
    {
        Assert.Throws<DomainRuleException>(() => Create());
        Assert.Throws<DomainRuleException>(() => AssessmentAuthorization.Create("p", "Kepala", Until, From, [AssessmentType.Sast], null, null, Now));
    }

    [Fact]
    public void Document_path_and_hash_come_together()
    {
        Assert.Throws<DomainRuleException>(() => AssessmentAuthorization.Create("p", "Kepala", From, Until, [AssessmentType.Sast], "authorizations/x", null, Now));
    }
}

public class AssetTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("staging.portal.example.ac.id")]
    [InlineData("ftp://staging.portal.example.ac.id/")]
    public void Web_assets_need_full_http_url(string locator) =>
        Assert.Throws<DomainRuleException>(() => Asset.Create("p", AssetType.WebApplication, "portal", locator, null, null, Now));

    [Fact]
    public void Credentials_in_urls_are_rejected() =>
        Assert.Throws<DomainRuleException>(() => Asset.Create("p", AssetType.Api, "api", "https://user:secret@api.example.ac.id/", null, null, Now));

    [Fact]
    public void Artifact_hash_only_for_desktop_artifacts()
    {
        var sha = new string('a', 64);
        Assert.Throws<DomainRuleException>(() => Asset.Create("p", AssetType.SourceRepository, "repo", "git.example.ac.id/x", sha, null, Now));
        Assert.Equal(sha, Asset.Create("p", AssetType.DesktopArtifact, "kasir", "KasirSetup-2.4.msi", sha, null, Now).ArtifactSha256);
    }

    [Fact]
    public void Every_asset_type_lists_its_capabilities_honestly()
    {
        foreach (var type in Enum.GetValues<AssetType>())
        {
            var capabilities = AssessmentCapabilityCatalog.For(type);
            Assert.NotEmpty(capabilities);
            Assert.NotEmpty(AssessmentCapabilityCatalog.PatternKindsFor(type));
            // Tersedia hanya untuk format yang importernya diuji dengan fixture nyata (ADR-0019).
            Assert.All(capabilities, c => Assert.Equal(ImporterStatus.Available, c.Status));
            Assert.All(capabilities, c => Assert.False(string.IsNullOrWhiteSpace(c.FindingCategory)));
            // Alat tanpa importer yang diuji tidak boleh tercantum (docs/18).
            foreach (var unsupported in new[] { "PyRIT", "Burp", "Nessus", "OpenVAS", "Nuclei", "garak", "promptfoo", "CodeQL", "Dependency-Check" })
            {
                Assert.DoesNotContain(capabilities, c => c.InputFormats.Any(f => f.Contains(unsupported, StringComparison.Ordinal)));
            }
        }
        Assert.Contains(AssessmentCapabilityCatalog.For(AssetType.WebApplication), c => c.Type == AssessmentType.Dast);
        Assert.Contains(AssessmentCapabilityCatalog.For(AssetType.SourceRepository), c => c.Type == AssessmentType.Sast);
        Assert.Contains(AssessmentCapabilityCatalog.For(AssetType.DesktopArtifact), c => c.Type == AssessmentType.DesktopArtifact);
        Assert.Contains(AssessmentCapabilityCatalog.For(AssetType.SourceRepository), c => c.InputFormats.Contains("Gitleaks JSON (secrets)"));
    }
}

public class ScopeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    private static ScopeRule Rule(ScopeRuleType type, ScopePatternKind kind, string pattern) =>
        ScopeRule.Create("p", "a", null, type, kind, pattern, null, Now);

    [Theory]
    [InlineData("src/**", "src/api/user.py", true)]
    [InlineData("src/*.py", "src/api/user.py", false)]
    [InlineData("src/*/user.py", "src/api/user.py", true)]
    [InlineData("config/?.yaml", "config/a.yaml", true)]
    public void Glob_matching(string pattern, string path, bool expected) => Assert.Equal(expected, GlobMatcher.IsMatch(pattern, path));

    [Fact]
    public void Exclusion_always_wins()
    {
        var rules = new[]
        {
            Rule(ScopeRuleType.Include, ScopePatternKind.PathGlob, "src/**"),
            Rule(ScopeRuleType.Exclude, ScopePatternKind.PathGlob, "src/tests/**"),
        };
        Assert.Equal(ScopeDecision.InScope, ScopeEvaluator.Decide(rules, ScopePatternKind.PathGlob, "src/api/user.py"));
        Assert.Equal(ScopeDecision.OutOfScope, ScopeEvaluator.Decide(rules, ScopePatternKind.PathGlob, "src/tests/test_user.py"));
        Assert.Equal(ScopeDecision.OutOfScope, ScopeEvaluator.Decide(rules, ScopePatternKind.PathGlob, "docs/readme.md"));
    }

    [Fact]
    public void Url_prefix_requires_http_url()
    {
        Assert.Throws<DomainRuleException>(() => Rule(ScopeRuleType.Include, ScopePatternKind.UrlPrefix, "staging.example.ac.id"));
        var rule = Rule(ScopeRuleType.Include, ScopePatternKind.UrlPrefix, "https://staging.example.ac.id/api/");
        Assert.True(rule.Matches(ScopePatternKind.UrlPrefix, "https://staging.example.ac.id/api/users"));
        Assert.False(rule.Matches(ScopePatternKind.UrlPrefix, "https://prod.example.ac.id/api/users"));
    }
}

public class AuditChainTests
{
    private static AuditRecord Record(int i) =>
        new($"0190{i:0000}-0000-7000-8000-000000000000", new DateTimeOffset(2026, 12, 20, 8, i, 0, TimeSpan.Zero), null, "project.created", "project", "p", "p", "{}");

    [Fact]
    public void Chain_detects_modified_entry()
    {
        var entries = new List<(AuditRecord Record, string PrevHash, string EntryHash)>();
        var prev = AuditChain.GenesisHash;
        for (var i = 0; i < 4; i++)
        {
            var r = Record(i);
            var hash = AuditChain.ComputeHash(prev, r);
            entries.Add((r, prev, hash));
            prev = hash;
        }
        Assert.Null(AuditChain.FindFirstBreak(entries));
        entries[2] = (entries[2].Record with { Action = "project.deleted" }, entries[2].PrevHash, entries[2].EntryHash);
        Assert.Equal(2, AuditChain.FindFirstBreak(entries));
    }
}

public class WorkspaceProfileTests
{
    [Fact]
    public void Requires_absolute_path_and_minimum_retention()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ws"));
        Assert.Throws<DomainRuleException>(() => WorkspaceProfile.Create("Tesis", "relatif/ws", true, null));
        Assert.Throws<DomainRuleException>(() => WorkspaceProfile.Create("Tesis", root, true, 7));
        Assert.Equal(365, WorkspaceProfile.Create("Tesis", root, true, 365).RetentionDays);
    }
}
