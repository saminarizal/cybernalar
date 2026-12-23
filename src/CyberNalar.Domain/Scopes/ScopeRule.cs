namespace CyberNalar.Domain.Scopes;

public enum ScopeRuleType
{
    Include,
    Exclude,
}

public enum ScopePatternKind
{
    PathGlob,
    UrlPrefix,
    Host,
    Package,
    ArtifactHash,
}

/// <summary>
/// Aturan cakupan di bawah satu otorisasi. Hasil impor yang tidak cocok dengan aturan "termasuk",
/// atau cocok dengan aturan "kecuali", dikarantina (tidak dibuang).
/// </summary>
public sealed record ScopeRule
{
    private ScopeRule(string id, string projectId, string authorizationId, string? assetId, ScopeRuleType ruleType, ScopePatternKind kind, string pattern, string? note, DateTimeOffset createdAt)
    {
        Id = id;
        ProjectId = projectId;
        AuthorizationId = authorizationId;
        AssetId = assetId;
        RuleType = ruleType;
        Kind = kind;
        Pattern = pattern;
        Note = note;
        CreatedAt = createdAt;
    }

    public string Id { get; }
    public string ProjectId { get; }
    public string AuthorizationId { get; }
    public string? AssetId { get; }
    public ScopeRuleType RuleType { get; }
    public ScopePatternKind Kind { get; }
    public string Pattern { get; }
    public string? Note { get; }
    public DateTimeOffset CreatedAt { get; }

    public static ScopeRule Create(string projectId, string authorizationId, string? assetId, ScopeRuleType ruleType, ScopePatternKind kind, string pattern, string? note, DateTimeOffset now) =>
        new(Text.NewId(), Text.Required(projectId, "Projects", 36), Text.Required(authorizationId, "Authorizations", 36), assetId, ruleType, kind, NormalizePattern(kind, pattern), Text.Optional(note, "Notes", 500), now);

    public static ScopeRule Restore(string id, string projectId, string authorizationId, string? assetId, ScopeRuleType ruleType, ScopePatternKind kind, string pattern, string? note, DateTimeOffset createdAt) =>
        new(id, projectId, authorizationId, assetId, ruleType, kind, pattern, note, createdAt);

    public bool Matches(ScopePatternKind kind, string value)
    {
        if (kind != Kind || string.IsNullOrEmpty(value))
        {
            return false;
        }
        return Kind switch
        {
            ScopePatternKind.PathGlob => GlobMatcher.IsMatch(Pattern, value.Replace('\\', '/')),
            ScopePatternKind.UrlPrefix => value.StartsWith(Pattern, StringComparison.OrdinalIgnoreCase),
            ScopePatternKind.Host => string.Equals(Pattern, value, StringComparison.OrdinalIgnoreCase) || value.EndsWith("." + Pattern, StringComparison.OrdinalIgnoreCase),
            ScopePatternKind.Package => value.StartsWith(Pattern.TrimEnd('*'), StringComparison.Ordinal),
            ScopePatternKind.ArtifactHash => string.Equals(Pattern, value, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static string NormalizePattern(ScopePatternKind kind, string pattern)
    {
        var p = Text.Required(pattern, "Scope pattern", 2048);
        switch (kind)
        {
            case ScopePatternKind.PathGlob:
                p = p.Replace('\\', '/');
                if (p.StartsWith('/') || p.Contains("../", StringComparison.Ordinal) || (p.Length > 1 && p[1] == ':'))
                {
                    throw new DomainRuleException("Path patterns must be relative to the asset root, e.g. src/** or config/*.yaml.");
                }
                return p;
            case ScopePatternKind.UrlPrefix:
                if (!Uri.TryCreate(p, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                {
                    throw new DomainRuleException("A URL prefix must be a full http(s) URL, e.g. https://staging.example.edu/api/.");
                }
                return p;
            case ScopePatternKind.Host:
                if (Uri.CheckHostName(p) == UriHostNameType.Unknown)
                {
                    throw new DomainRuleException("Invalid host. Example: staging.example.edu.");
                }
                return p.ToLowerInvariant();
            case ScopePatternKind.Package:
                if (!p.StartsWith("pkg:", StringComparison.Ordinal))
                {
                    throw new DomainRuleException("Package patterns use purl format, e.g. pkg:pypi/django or pkg:npm/*.");
                }
                return p;
            case ScopePatternKind.ArtifactHash:
                p = p.ToLowerInvariant();
                if (!Text.IsSha256Hex(p))
                {
                    throw new DomainRuleException("An artifact hash must be SHA-256 (64 hexadecimal characters).");
                }
                return p;
            default:
                throw new DomainRuleException("Unknown pattern type.");
        }
    }
}

public enum ScopeDecision
{
    InScope,
    OutOfScope,
}

/// <summary>Keputusan cakupan untuk satu hasil impor (kolom <c>raw_results.scope_decision</c>).</summary>
public enum ScopeOutcome
{
    /// <summary>Cocok dengan aturan "termasuk" dan tidak dikecualikan.</summary>
    InScope,

    /// <summary>Tidak cocok dengan aturan "termasuk" mana pun: disimpan, tidak menjadi temuan.</summary>
    OutOfScopeQuarantined,

    /// <summary>Cocok dengan aturan "kecuali": disimpan, tidak menjadi temuan.</summary>
    Excluded,
}

/// <summary>Satu nilai lokasi hasil yang dapat dicocokkan dengan aturan cakupan.</summary>
public readonly record struct ScopeValue(ScopePatternKind Kind, string Value);

/// <summary>Menentukan apakah lokasi hasil berada dalam cakupan. Pengecualian selalu menang.</summary>
public static class ScopeEvaluator
{
    public static ScopeDecision Decide(IEnumerable<ScopeRule> rules, ScopePatternKind kind, string value)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var list = rules.ToList();
        if (list.Any(r => r.RuleType == ScopeRuleType.Exclude && r.Matches(kind, value)))
        {
            return ScopeDecision.OutOfScope;
        }
        return list.Any(r => r.RuleType == ScopeRuleType.Include && r.Matches(kind, value)) ? ScopeDecision.InScope : ScopeDecision.OutOfScope;
    }

    /// <summary>
    /// Keputusan atas beberapa nilai lokasi satu hasil (mis. path manifest dan purl paket, atau URL dan host).
    /// Pengecualian pada nilai mana pun menang; hasil tanpa nilai lokasi dikarantina karena cakupannya tidak dapat dibuktikan.
    /// </summary>
    public static ScopeOutcome DecideAll(IReadOnlyCollection<ScopeRule> rules, IReadOnlyCollection<ScopeValue> values)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Any(v => rules.Any(r => r.RuleType == ScopeRuleType.Exclude && r.Matches(v.Kind, v.Value))))
        {
            return ScopeOutcome.Excluded;
        }
        return values.Any(v => rules.Any(r => r.RuleType == ScopeRuleType.Include && r.Matches(v.Kind, v.Value)))
            ? ScopeOutcome.InScope
            : ScopeOutcome.OutOfScopeQuarantined;
    }
}
