using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Ai;
using CyberNalar.Domain;
using CyberNalar.Domain.Ai;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Desktop.ViewModels.Ai;

/// <summary>Baris antrean Analis AI / Tinjauan validasi.</summary>
public sealed record AiQueueRowViewModel(AiQueueItem Item)
{
    public string FindingId => Item.FindingId;
    public string Key => Item.DisplayKey;
    public string Title => Item.Title;
    public string SeverityText => Labels.ForSeverity(Item.Severity).Text;
    public string SeverityTone => Labels.ForSeverity(Item.Severity).Tone;
    public string ValidationText => Labels.ForValidation(Item.Validation).Text;
    public string ValidationTone => Labels.ForValidation(Item.Validation).Tone;
    public string ValidationIcon => Labels.ForValidation(Item.Validation).Icon;
    public bool HasHypothesis => Item.Label is not null;
    public string HypothesisText => Item.Label is null ? (Item.AnalyzedAt is null ? "Not analyzed by AI" : "Hypothesis without an evidence basis") : Labels.ForHypothesis(Item.Label);
    public string PriorityText => Item.PriorityRank is { } r ? $"Priority #{r}" : "Not ranked";
}

public sealed record AiLineViewModel(string ItemPath, string Text, string Basis, bool Grounded, string? Extra = null)
{
    public string GroundText => Grounded ? Basis : "No valid evidence basis/reference";
    public string Tone => Grounded ? "neutral" : "warning";
}

public sealed record AiReferenceViewModel(AiReferenceView Reference)
{
    public string Id => Reference.RefId;
    public string Title => string.IsNullOrEmpty(Reference.Section) ? Reference.Title : $"{Reference.Title} › {Reference.Section}";
    public string Source => $"{Reference.SourceId} @ {Reference.SourceVersion}";
    public string License => Reference.License;
    public string Uri => Reference.Uri;
    public string CitedText => Reference.Cited ? "Cited" : "Provided, not cited";
    public string CitedTone => Reference.Cited ? "ai" : "neutral";
}

public sealed record AiReviewEntryViewModel(AiReviewView Review)
{
    public string Verdict => Review.Verdict switch
    {
        AiReviewVerdict.Accepted => "Accepted by analyst",
        AiReviewVerdict.Rejected => "Rejected by analyst",
        _ => "Needs revision",
    };

    public string Note => string.IsNullOrEmpty(Review.Note) ? "—" : Review.Note;
    public string When => Review.ReviewedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"));
    public string Items => Review.Items.Count == 0 ? "No per-item confirmation"
        : $"{Review.Items.Count(i => i.Verdict == AiItemVerdict.Agree)} agree · {Review.Items.Count(i => i.Verdict == AiItemVerdict.Disagree)} disagree · {Review.Items.Count(i => i.Verdict == AiItemVerdict.Unsure)} unsure";
}

/// <summary>Konfirmasi satu butir analisis oleh analis (bukti teramati, inferensi, atau hipotesis).</summary>
public sealed partial class ReviewItemChoiceViewModel(AiLineViewModel line) : ObservableObject
{
    public static IReadOnlyList<string> Options { get; } = ["—", "Agree", "Disagree", "Unsure"];

    public AiLineViewModel Line { get; } = line;

    [ObservableProperty] private string _choice = "—";
    [ObservableProperty] private string _note = string.Empty;

    public AiReviewItem? ToReview() => Choice switch
    {
        "Agree" => new AiReviewItem(Line.ItemPath, AiItemVerdict.Agree, Note),
        "Disagree" => new AiReviewItem(Line.ItemPath, AiItemVerdict.Disagree, Note),
        "Unsure" => new AiReviewItem(Line.ItemPath, AiItemVerdict.Unsure, Note),
        _ => null,
    };
}

/// <summary>
/// Satu analisis AI yang ditampilkan dengan lima bagian terpisah: bukti teramati, inferensi model, rujukan
/// pendukung, informasi yang hilang, dan keterbatasan model (ADR-0021).
/// </summary>
public sealed class AiAnalysisDetailViewModel
{
    public AiAnalysisDetailViewModel(AiAnalysisView view)
    {
        View = view;
        var o = view.Output;
        Summary = o?["summary"]?.GetValue<string>() ?? o?["overview"]?.GetValue<string>() ?? o?["rationale"]?.GetValue<string>() ?? string.Empty;
        foreach (var (item, i) in Items(o, "observed_evidence"))
        {
            var ratio = item["support_ratio"]?.GetValue<double>();
            Observed.Add(new AiLineViewModel($"observed_evidence[{i}]", Str(item, "statement"), $"Evidence {Str(item, "evidence_id")}", true,
                ratio is { } r ? $"text match {r.ToString("P0", CultureInfo.GetCultureInfo("en-US"))}" : null));
        }
        foreach (var (item, i) in Items(o, "inferences"))
        {
            Inferences.Add(new AiLineViewModel($"inferences[{i}]", Str(item, "statement"), $"Basis: {Basis(item)}", item["grounded"]?.GetValue<bool>() ?? false,
                Str(item, "confidence") switch { "high" => "high model confidence", "medium" => "medium model confidence", "low" => "low model confidence", _ => null }));
        }
        if (o?["assessment"] is JsonObject a)
        {
            Assessment = new AiLineViewModel("assessment", Str(a, "rationale"), $"Basis: {Basis(a)}", a["grounded"]?.GetValue<bool>() ?? false, HypothesisRaw(Str(a, "hypothesis")));
        }
        foreach (var (item, i) in Items(o, "remediation"))
        {
            Remediation.Add(new AiLineViewModel($"remediation[{i}]", Str(item, "step"), $"References: {Basis(item)}", item["referenced"]?.GetValue<bool>() ?? false));
        }
        foreach (var (item, i) in Items(o, "cwe_suggestions"))
        {
            var known = item["known_cwe"]?.GetValue<bool?>();
            CweSuggestions.Add(new AiLineViewModel($"cwe_suggestions[{i}]", $"CWE-{item["cwe_id"]?.GetValue<int>()}: {Str(item, "rationale")}", $"Basis: {Basis(item)}",
                known != false, known == false ? "not in the loaded CWE catalog" : null));
        }
        foreach (var (item, _) in Items(o, "verified_points"))
        {
            Observed.Add(new AiLineViewModel("summary", Str(item, "statement"), $"Confirmed findings: {Basis(item)}", true));
        }
        foreach (var (item, _) in Items(o, "hypothesis_points"))
        {
            Inferences.Add(new AiLineViewModel("summary", Str(item, "statement"), $"Not validated: {Basis(item)}", (item["based_on"] as JsonArray)?.Count > 0));
        }
        foreach (var (item, _) in Items(o, "recommended_next_steps"))
        {
            Remediation.Add(new AiLineViewModel("summary", Str(item, "statement"), $"Basis: {Basis(item)}", (item["based_on"] as JsonArray)?.Count > 0));
        }
        Missing = Strings(o, "missing_information");
        Limitations = Strings(o, "limitations");
        References = view.References.Select(r => new AiReferenceViewModel(r)).ToList();
        Reviews = view.Reviews.Select(r => new AiReviewEntryViewModel(r)).ToList();
        ReviewChoices = Observed.Concat(Inferences).Concat(Assessment is null ? [] : [Assessment]).Concat(Remediation)
            .Where(l => l.ItemPath != "summary").Select(l => new ReviewItemChoiceViewModel(l)).ToList();
    }

    public AiAnalysisView View { get; }
    public string Id => View.Id;
    public string Summary { get; }
    public List<AiLineViewModel> Observed { get; } = [];
    public List<AiLineViewModel> Inferences { get; } = [];
    public AiLineViewModel? Assessment { get; }
    public List<AiLineViewModel> Remediation { get; } = [];
    public List<AiLineViewModel> CweSuggestions { get; } = [];
    public IReadOnlyList<string> Missing { get; }
    public IReadOnlyList<string> Limitations { get; }
    public IReadOnlyList<AiReferenceViewModel> References { get; }
    public IReadOnlyList<AiReviewEntryViewModel> Reviews { get; }
    public IReadOnlyList<ReviewItemChoiceViewModel> ReviewChoices { get; }

    public bool Failed => View.Status != "completed";
    public bool HasLabel => View.Label is not null;
    public bool HasCwe => CweSuggestions.Count > 0;
    public bool HasReferences => References.Count > 0;
    public bool HasReviews => Reviews.Count > 0;
    public bool HasAssessment => Assessment is not null;
    public string HypothesisText => View.Label is { } l ? Labels.ForHypothesis(l)
        : View.Kind == "finding_analysis" ? "Hypothesis not shown: not supported by valid evidence" : KindText;
    public string KindText => View.Kind switch
    {
        "correlation_review" => "Correlation review",
        "assessment_summary" => "Assessment summary",
        _ => "Finding analysis",
    };

    public string ModelLine => $"Model {View.ModelName} · {(View.Locality == AiLocality.Local ? "lokal" : "jarak jauh")} · analysis version {View.VersionNo} · prompt {View.PromptVersion ?? "—"}"
        + (View.DataLeftDevice ? " · data sent off the device (with consent)" : string.Empty);

    public string When => View.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"));

    public string GroundingText
    {
        get
        {
            var g = View.Grounding;
            if (g is null)
            {
                return Failed ? $"Analysis failed ({View.ErrorCode})." : "No grounding report.";
            }
            var validity = g["citation_validity"]?.GetValue<double?>();
            var flags = (g["flags"] as JsonArray)?.Count ?? 0;
            var rejected = (g["rejected_items"] as JsonArray)?.Count ?? 0;
            return $"Valid citations {(validity is { } v ? v.ToString("P0", CultureInfo.GetCultureInfo("en-US")) : "—")} · {Counted.Of(flags, "flag")} · {Counted.Of(rejected, "item")} rejected";
        }
    }

    public string UsageText
    {
        get
        {
            var u = View.Usage?.OfType<JsonObject>().LastOrDefault();
            if (u is null)
            {
                return string.Empty;
            }
            var ms = u["total_ms"]?.GetValue<double?>();
            var tps = u["output_tokens_per_s"]?.GetValue<double?>();
            return $"{(ms is { } m ? (m / 1000).ToString("0.0", CultureInfo.GetCultureInfo("en-US")) + " detik" : "—")}"
                + (tps is { } t ? $" · {t.ToString("0.0", CultureInfo.GetCultureInfo("en-US"))} tokens/s" : string.Empty)
                + (View.KbSnapshotId is { } kb ? $" · knowledge base {kb}" : " · no knowledge base references");
        }
    }

    private static string HypothesisRaw(string h) => h switch
    {
        "likely_true_positive" => "Model hypothesis: likely true positive",
        "likely_false_positive" => "Model hypothesis: likely false positive",
        _ => "Model hypothesis: insufficient evidence",
    };

    private static IEnumerable<(JsonObject Item, int Index)> Items(JsonObject? o, string key) =>
        (o?[key] as JsonArray ?? []).OfType<JsonObject>().Select((x, i) => (x, i));

    private static IReadOnlyList<string> Strings(JsonObject? o, string key) =>
        (o?[key] as JsonArray ?? []).Select(x => x?.GetValue<string>() ?? string.Empty).Where(s => s.Length > 0).ToList();

    private static string Str(JsonObject o, string key) => o[key]?.GetValue<string>() ?? string.Empty;

    private static string Basis(JsonObject o) => o["based_on"] is JsonArray { Count: > 0 } b ? string.Join(", ", b.Select(x => x?.GetValue<string>())) : "—";
}

public sealed record PriorityRowViewModel(PriorityItemView Item)
{
    public string FindingId => Item.FindingId;
    public string Rank => $"#{Item.Rank}";
    public string Key => Item.DisplayKey;
    public string Title => Item.Title;
    public string Score => Item.Score.ToString("0.000", CultureInfo.InvariantCulture);
    public string SeverityText => $"{Labels.ForSeverity(Item.Severity).Text} · technical {(Item.TechnicalSeverity is { } t ? t.ToString("0.0", CultureInfo.InvariantCulture) : "—")}";
    public string SeverityTone => Labels.ForSeverity(Item.Severity).Tone;

    public string Why
    {
        get
        {
            var up = (Item.Why["raised_by"] as JsonArray ?? []).Select(x => Criterion(x?.GetValue<string>())).ToList();
            var down = (Item.Why["held_back_by"] as JsonArray ?? []).Select(x => Criterion(x?.GetValue<string>())).ToList();
            var imputed = Item.Components.OfType<JsonObject>().Where(c => c["imputed"]?.GetValue<bool>() == true).Select(c => Criterion(c["criterion"]?.GetValue<string>())).ToList();
            return $"Raised: {(up.Count == 0 ? "—" : string.Join(", ", up))} · Lowered: {(down.Count == 0 ? "—" : string.Join(", ", down))}"
                + (imputed.Count == 0 ? string.Empty : $" · missing data filled with the median: {string.Join(", ", imputed)}");
        }
    }

    public static string Criterion(string? id) => id switch
    {
        "technical_severity" => "technical severity",
        "exploitation_evidence" => "exploit evidence",
        "asset_criticality" => "asset criticality",
        "evidence_confidence" => "evidence confidence",
        _ => id ?? "—",
    };
}

public sealed record KbSourceCardViewModel(KbSourceView Source, bool Offline)
{
    public string SourceId => Source.SourceId;
    public string Title => Source.Title;
    public string Version => Source.ActiveVersion ?? "Not loaded";
    public string License => Source.License;
    public string Counts => Source.DocCount is { } d ? $"{Counted.Of(d, "document")} · {Counted.Of(Source.ChunkCount, "chunk")}" + (Source.SupersededVersions > 0 ? $" · {Source.SupersededVersions} older versions" : string.Empty) : "—";
    public bool Loaded => Source.ActiveVersion is not null;

    public string Age => Source.IngestedAt is { } at
        ? $"Loaded {Counted.Of((int)Math.Max(0, (DateTimeOffset.UtcNow - at).TotalDays), "day")} ago"
        : "Age: none";

    public string AgeTone => Source.IngestedAt is { } at ? ((DateTimeOffset.UtcNow - at).TotalDays > 30 ? "warning" : "success") : "neutral";
    public bool CanUpdateOnline => !Offline && KnowledgeBaseService.OfficialSources.Contains(Source.SourceId);
    public bool IsRecordSource => Source.SourceId is "cve" or "github-advisories";
}

public sealed record KbHitViewModel(KbHitView Hit)
{
    public string Tag => Hit.CweIds.Count > 0 ? $"CWE-{Hit.CweIds[0]}" : Hit.SourceId;
    public string Title => string.IsNullOrEmpty(Hit.Section) ? Hit.Title : $"{Hit.Title} › {Hit.Section}";
    public string Source => $"{Hit.SourceId} @ {Hit.Version} · {Hit.License}";
    public string Excerpt => Hit.Text.Length <= 280 ? Hit.Text : Hit.Text[..280] + "…";
    public string Uri => Hit.Uri;
}

public sealed record ChoiceOption<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public static class AiText
{
    /// <summary>Nama tahap job engine (app/jobs/ai_jobs.py) dalam bahasa antarmuka.</summary>
    public static string Stage(AiJobProgress p)
    {
        var label = p.Stage switch
        {
            "queued" => "In engine queue",
            "analyzing" => "The model is analyzing (retrieving references, structured output, evidence basis checks)",
            "narrating" => "The model is drafting a summary",
            "reading" => "Reading and chunking the document",
            "indexing" => "Building search index",
            _ => p.Stage,
        };
        return p.Total is { } total and > 1 ? $"{label} · {p.Done}/{total}" : label + "…";
    }
}
