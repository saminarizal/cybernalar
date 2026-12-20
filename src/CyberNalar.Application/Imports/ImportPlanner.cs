using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CyberNalar.Application.Engine;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Application.Imports;

/// <summary>Satu hasil mentah beserta keputusan cakupannya.</summary>
public sealed record PlannedRawResult(RawResultDto Raw, ScopeOutcome Scope);

/// <summary>
/// Temuan yang akan dibuat atau digabung. <see cref="Fingerprint"/> sudah dicakup ke aset sehingga
/// path relatif yang sama di dua repositori berbeda tidak tergabung.
/// </summary>
public sealed record PlannedFinding(
    string Fingerprint,
    string Title,
    string? Description,
    FindingType Type,
    Severity Severity,
    string? Confidence,
    string? PrimaryLocation,
    IReadOnlyList<int> CweIds,
    IReadOnlyList<string> VulnIds,
    IReadOnlyList<string> MemberPointers,
    string CorrelationRule);

public sealed record ImportPlan(IReadOnlyList<PlannedRawResult> RawResults, IReadOnlyList<PlannedFinding> Findings)
{
    public int InScopeCount => RawResults.Count(r => r.Scope == ScopeOutcome.InScope);

    public int QuarantinedCount => RawResults.Count(r => r.Scope != ScopeOutcome.InScope);
}

/// <summary>
/// Logika murni yang mengubah hasil engine menjadi rencana penyimpanan: keputusan cakupan per hasil,
/// fingerprint yang dicakup ke aset, dan kandidat yang hanya beranggotakan hasil dalam cakupan.
/// </summary>
public static class ImportPlanner
{
    public static ImportPlan Plan(ImportParseResult result, Asset asset, IReadOnlyCollection<ScopeRule> rules)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(rules);
        var applicable = rules.Where(r => r.AssetId is null || r.AssetId == asset.Id).ToList();
        var planned = result.RawResults.Select(r => new PlannedRawResult(r, ScopeEvaluator.DecideAll(applicable, ScopeValues(r, asset)))).ToList();
        var inScope = planned.Where(p => p.Scope == ScopeOutcome.InScope).Select(p => p.Raw.JsonPointer).ToHashSet(StringComparer.Ordinal);
        var findings = new List<PlannedFinding>();
        foreach (var candidate in result.CandidateFindings)
        {
            var members = candidate.RawPointers.Where(inScope.Contains).ToList();
            if (members.Count == 0)
            {
                continue;
            }
            var type = asset.Type == AssetType.DesktopArtifact ? FindingType.DesktopArtifact : ParseType(candidate.FindingType);
            findings.Add(new PlannedFinding(
                ScopedFingerprint(candidate.Fingerprint, asset.Id),
                candidate.Title,
                candidate.Description,
                type,
                ParseSeverity(candidate.Severity),
                candidate.Confidence,
                PrimaryLocation(candidate),
                candidate.CweIds,
                candidate.VulnIds,
                members,
                members.Count == 1 ? "primary" : candidate.CorrelationRule));
        }
        return new ImportPlan(planned, findings);
    }

    /// <summary>sha256(fingerprint engine | id aset): identitas temuan per proyek (UNIQUE project_id, fingerprint).</summary>
    public static string ScopedFingerprint(string engineFingerprint, string assetId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{engineFingerprint}|{assetId}")));

    /// <summary>Nilai lokasi yang dicocokkan dengan aturan cakupan untuk satu hasil.</summary>
    public static IReadOnlyList<ScopeValue> ScopeValues(RawResultDto raw, Asset asset)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(asset);
        var values = new List<ScopeValue>();
        if (raw.Web is { } web && Uri.TryCreate(web.Url, UriKind.Absolute, out var url))
        {
            values.Add(new ScopeValue(ScopePatternKind.UrlPrefix, web.Url));
            values.Add(new ScopeValue(ScopePatternKind.Host, url.Host));
        }
        else if (raw.Location?.Uri is { } uri && IsRelativePath(uri))
        {
            values.Add(new ScopeValue(ScopePatternKind.PathGlob, uri));
        }
        if (raw.Package is { } pkg)
        {
            if (pkg.Manifest is { } manifest && IsRelativePath(manifest) && !values.Contains(new ScopeValue(ScopePatternKind.PathGlob, manifest)))
            {
                values.Add(new ScopeValue(ScopePatternKind.PathGlob, manifest));
            }
            if (Purl(pkg) is { } purl)
            {
                values.Add(new ScopeValue(ScopePatternKind.Package, purl));
            }
        }
        if (asset.Type == AssetType.DesktopArtifact && asset.ArtifactSha256 is { } sha)
        {
            values.Add(new ScopeValue(ScopePatternKind.ArtifactHash, sha));
        }
        return values;
    }

    /// <summary>purl ringkas (pkg:tipe/nama) untuk aturan cakupan berjenis paket. Ekosistem tak dikenal: tidak ada purl.</summary>
    public static string? Purl(PackageDto package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var type = package.Ecosystem switch
        {
            "PyPI" => "pypi",
            "npm" => "npm",
            "NuGet" => "nuget",
            "Go" => "golang",
            "crates.io" => "cargo",
            "Packagist" => "composer",
            "Maven" => "maven",
            "RubyGems" => "gem",
            _ => null,
        };
        if (type is null)
        {
            return null;
        }
        var name = type == "pypi"
            ? System.Text.RegularExpressions.Regex.Replace(package.Name.Trim().ToLowerInvariant(), "[-_.]+", "-")
            : package.Name.Trim();
        return $"pkg:{type}/{name}";
    }

    private static bool IsRelativePath(string value) =>
        !value.StartsWith('/') && !value.Contains("://", StringComparison.Ordinal) && !(value.Length > 1 && value[1] == ':');

    private static string? PrimaryLocation(CandidateFindingDto candidate)
    {
        if (candidate.Package is { } pkg)
        {
            var manifest = pkg.Manifest ?? candidate.Location?.Uri;
            var version = pkg.Version is null ? string.Empty : "@" + pkg.Version;
            return manifest is null ? $"{pkg.Name}{version}" : $"{manifest} · {pkg.Name}{version}";
        }
        if (candidate.Web is { } web)
        {
            return string.IsNullOrEmpty(web.Method) ? web.Url : $"{web.Method} {web.Url}";
        }
        if (candidate.Location?.Uri is { } uri)
        {
            return candidate.Location.StartLine is { } line ? string.Create(CultureInfo.InvariantCulture, $"{uri}:{line}") : uri;
        }
        return null;
    }

    public static Severity ParseSeverity(string value) => value switch
    {
        "critical" => Severity.Critical,
        "high" => Severity.High,
        "medium" => Severity.Medium,
        "low" => Severity.Low,
        "info" => Severity.Info,
        _ => Severity.None,
    };

    public static FindingType ParseType(string value) => value switch
    {
        "web" => FindingType.Web,
        "dependency" => FindingType.Dependency,
        "desktop_artifact" => FindingType.DesktopArtifact,
        "configuration" => FindingType.Configuration,
        _ => FindingType.Code,
    };
}
