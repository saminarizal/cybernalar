using System.Net;
using System.Text.RegularExpressions;


namespace CyberNalar.Domain.Ai;

public enum AiLocality
{
    Local,
    Remote,
}

/// <summary>
/// Aturan lokalitas model (ADR-0013), sama dengan engine: hanya Ollama di alamat loopback dengan model bukan
/// <c>*-cloud</c>/<c>*:cloud</c> yang lokal. OpenAI-compatible dan 9Router selalu jarak jauh.
/// </summary>
public static class AiLocalityRule
{
    public const string Ollama = "ollama";
    public const string OpenAiCompatible = "openai_compatible";
    public const string NineRouter = "9router";

    public static IReadOnlyList<string> ProviderKinds { get; } = [Ollama, OpenAiCompatible, NineRouter];

    public static AiLocality Classify(string providerKind, string baseUrl, string model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!string.Equals(providerKind, Ollama, StringComparison.Ordinal))
        {
            return AiLocality.Remote;
        }
        if (model.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase) || model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase))
        {
            return AiLocality.Remote;
        }
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
        {
            return AiLocality.Remote;
        }
        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return AiLocality.Local;
        }
        return IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip) ? AiLocality.Local : AiLocality.Remote;
    }
}

public enum AiReviewVerdict
{
    Accepted,
    Rejected,
    NeedsRevision,
}

public enum AiItemVerdict
{
    Agree,
    Disagree,
    Unsure,
}

public sealed record AiReviewItem(string ItemPath, AiItemVerdict Verdict, string? Note);

/// <summary>
/// Tinjauan manusia atas satu analisis AI (ADR-0021). Menerima atau menolak analisis tidak mengubah status
/// validasi temuan; keputusan validasi tetap lewat <c>HumanValidation</c> dengan justifikasinya sendiri.
/// </summary>
public sealed partial record AiAnalysisReview
{
    public const int MinimumNoteLength = 10;

    private AiAnalysisReview(AiReviewVerdict verdict, string note, IReadOnlyList<AiReviewItem> items)
    {
        Verdict = verdict;
        Note = note;
        Items = items;
    }

    public AiReviewVerdict Verdict { get; }
    public string Note { get; }
    public IReadOnlyList<AiReviewItem> Items { get; }

    public static AiAnalysisReview Create(AiReviewVerdict verdict, string? note, IEnumerable<AiReviewItem>? items)
    {
        var clean = (note ?? string.Empty).Trim();
        if (clean.Length > 2000)
        {
            throw new DomainRuleException("Review notes are limited to 2,000 characters.");
        }
        if (verdict != AiReviewVerdict.Accepted && clean.Length < MinimumNoteLength)
        {
            throw new DomainRuleException($"Rejecting or requesting revision of an AI analysis requires a note of at least {MinimumNoteLength} characters.");
        }
        var list = new List<AiReviewItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items ?? [])
        {
            if (!ItemPathPattern().IsMatch(item.ItemPath) || !seen.Add(item.ItemPath))
            {
                throw new DomainRuleException($"Invalid review item: {item.ItemPath}");
            }
            var itemNote = item.Note?.Trim();
            if (item.Verdict == AiItemVerdict.Disagree && string.IsNullOrEmpty(itemNote))
            {
                throw new DomainRuleException("Items that are not approved need a note.");
            }
            list.Add(item with { Note = string.IsNullOrEmpty(itemNote) ? null : itemNote });
        }
        return new AiAnalysisReview(verdict, clean, list);
    }

    [GeneratedRegex(@"^(observed_evidence|inferences|remediation|cwe_suggestions|references_used)\[\d{1,2}\]$|^(assessment|summary)$")]
    private static partial Regex ItemPathPattern();
}

public enum PriorityMethod
{
    Topsis,
    PrioV1,
    SeverityOnly,
}

public enum PriorityWeighting
{
    Equal,
    Entropy,
    Ahp,
    Custom,
}
