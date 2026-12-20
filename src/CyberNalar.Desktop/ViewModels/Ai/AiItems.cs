using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Ai;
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
    public string HypothesisText => Item.Label is null ? (Item.AnalyzedAt is null ? "Belum dianalisis AI" : "Hipotesis tanpa dasar bukti") : Labels.ForHypothesis(Item.Label);
    public string PriorityText => Item.PriorityRank is { } r ? $"Prioritas #{r}" : "Belum diperingkat";
}

public sealed record AiLineViewModel(string ItemPath, string Text, string Basis, bool Grounded, string? Extra = null)
{
    public string GroundText => Grounded ? Basis : "Tanpa dasar bukti/rujukan yang valid";
    public string Tone => Grounded ? "neutral" : "warning";
}

public sealed record AiReferenceViewModel(AiReferenceView Reference)
{
    public string Id => Reference.RefId;
    public string Title => string.IsNullOrEmpty(Reference.Section) ? Reference.Title : $"{Reference.Title} › {Reference.Section}";
    public string Source => $"{Reference.SourceId} @ {Reference.SourceVersion}";
    public string License => Reference.License;
    public string Uri => Reference.Uri;
    public string CitedText => Reference.Cited ? "Dikutip" : "Diberikan, tidak dikutip";
    public string CitedTone => Reference.Cited ? "ai" : "neutral";
}

public sealed record AiReviewEntryViewModel(AiReviewView Review)
{
    public string Verdict => Review.Verdict switch
    {
        AiReviewVerdict.Accepted => "Diterima analis",
        AiReviewVerdict.Rejected => "Ditolak analis",
        _ => "Perlu revisi",
    };

    public string Note => string.IsNullOrEmpty(Review.Note) ? "—" : Review.Note;
    public string When => Review.ReviewedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"));
    public string Items => Review.Items.Count == 0 ? "Tanpa konfirmasi per butir"
        : $"{Review.Items.Count(i => i.Verdict == AiItemVerdict.Agree)} setuju · {Review.Items.Count(i => i.Verdict == AiItemVerdict.Disagree)} tidak setuju · {Review.Items.Count(i => i.Verdict == AiItemVerdict.Unsure)} ragu";
}

/// <summary>Konfirmasi satu butir analisis oleh analis (bukti teramati, inferensi, atau hipotesis).</summary>
public sealed partial class ReviewItemChoiceViewModel(AiLineViewModel line) : ObservableObject
{
    public static IReadOnlyList<string> Options { get; } = ["—", "Setuju", "Tidak setuju", "Ragu"];

    public AiLineViewModel Line { get; } = line;

    [ObservableProperty] private string _choice = "—";
    [ObservableProperty] private string _note = string.Empty;

    public AiReviewItem? ToReview() => Choice switch
    {
        "Setuju" => new AiReviewItem(Line.ItemPath, AiItemVerdict.Agree, Note),
        "Tidak setuju" => new AiReviewItem(Line.ItemPath, AiItemVerdict.Disagree, Note),
        "Ragu" => new AiReviewItem(Line.ItemPath, AiItemVerdict.Unsure, Note),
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
            Observed.Add(new AiLineViewModel($"observed_evidence[{i}]", Str(item, "statement"), $"Bukti {Str(item, "evidence_id")}", true,
                ratio is { } r ? $"kecocokan teks {r.ToString("P0", CultureInfo.GetCultureInfo("id-ID"))}" : null));
        }
        foreach (var (item, i) in Items(o, "inferences"))
        {
            Inferences.Add(new AiLineViewModel($"inferences[{i}]", Str(item, "statement"), $"Dasar: {Basis(item)}", item["grounded"]?.GetValue<bool>() ?? false,
                Str(item, "confidence") switch { "high" => "keyakinan model tinggi", "medium" => "keyakinan model sedang", "low" => "keyakinan model rendah", _ => null }));
        }
        if (o?["assessment"] is JsonObject a)
        {
            Assessment = new AiLineViewModel("assessment", Str(a, "rationale"), $"Dasar: {Basis(a)}", a["grounded"]?.GetValue<bool>() ?? false, HypothesisRaw(Str(a, "hypothesis")));
        }
        foreach (var (item, i) in Items(o, "remediation"))
        {
            Remediation.Add(new AiLineViewModel($"remediation[{i}]", Str(item, "step"), $"Rujukan: {Basis(item)}", item["referenced"]?.GetValue<bool>() ?? false));
        }
        foreach (var (item, i) in Items(o, "cwe_suggestions"))
        {
            var known = item["known_cwe"]?.GetValue<bool?>();
            CweSuggestions.Add(new AiLineViewModel($"cwe_suggestions[{i}]", $"CWE-{item["cwe_id"]?.GetValue<int>()}: {Str(item, "rationale")}", $"Dasar: {Basis(item)}",
                known != false, known == false ? "tidak ada di katalog CWE yang dimuat" : null));
        }
        foreach (var (item, _) in Items(o, "verified_points"))
        {
            Observed.Add(new AiLineViewModel("summary", Str(item, "statement"), $"Temuan terkonfirmasi: {Basis(item)}", true));
        }
        foreach (var (item, _) in Items(o, "hypothesis_points"))
        {
            Inferences.Add(new AiLineViewModel("summary", Str(item, "statement"), $"Belum divalidasi: {Basis(item)}", (item["based_on"] as JsonArray)?.Count > 0));
        }
        foreach (var (item, _) in Items(o, "recommended_next_steps"))
        {
            Remediation.Add(new AiLineViewModel("summary", Str(item, "statement"), $"Dasar: {Basis(item)}", (item["based_on"] as JsonArray)?.Count > 0));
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
        : View.Kind == "finding_analysis" ? "Hipotesis tidak ditampilkan: tidak didukung bukti yang valid" : KindText;
    public string KindText => View.Kind switch
    {
        "correlation_review" => "Tinjauan korelasi",
        "assessment_summary" => "Ringkasan asesmen",
        _ => "Analisis temuan",
    };

    public string ModelLine => $"Model {View.ModelName} · {(View.Locality == AiLocality.Local ? "lokal" : "jarak jauh")} · versi analisis {View.VersionNo} · prompt {View.PromptVersion ?? "—"}"
        + (View.DataLeftDevice ? " · data dikirim ke luar perangkat (dengan persetujuan)" : string.Empty);

    public string When => View.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"));

    public string GroundingText
    {
        get
        {
            var g = View.Grounding;
            if (g is null)
            {
                return Failed ? $"Analisis gagal ({View.ErrorCode})." : "Tanpa laporan grounding.";
            }
            var validity = g["citation_validity"]?.GetValue<double?>();
            var flags = (g["flags"] as JsonArray)?.Count ?? 0;
            var rejected = (g["rejected_items"] as JsonArray)?.Count ?? 0;
            return $"Kutipan valid {(validity is { } v ? v.ToString("P0", CultureInfo.GetCultureInfo("id-ID")) : "—")} · {flags} tanda · {rejected} butir ditolak";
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
            return $"{(ms is { } m ? (m / 1000).ToString("0.0", CultureInfo.GetCultureInfo("id-ID")) + " detik" : "—")}"
                + (tps is { } t ? $" · {t.ToString("0.0", CultureInfo.GetCultureInfo("id-ID"))} token/detik" : string.Empty)
                + (View.KbSnapshotId is { } kb ? $" · basis pengetahuan {kb}" : " · tanpa rujukan basis pengetahuan");
        }
    }

    private static string HypothesisRaw(string h) => h switch
    {
        "likely_true_positive" => "Hipotesis model: kemungkinan positif benar",
        "likely_false_positive" => "Hipotesis model: kemungkinan positif palsu",
        _ => "Hipotesis model: bukti tidak cukup",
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
    public string SeverityText => $"{Labels.ForSeverity(Item.Severity).Text} · teknis {(Item.TechnicalSeverity is { } t ? t.ToString("0.0", CultureInfo.InvariantCulture) : "—")}";
    public string SeverityTone => Labels.ForSeverity(Item.Severity).Tone;

    public string Why
    {
        get
        {
            var up = (Item.Why["raised_by"] as JsonArray ?? []).Select(x => Criterion(x?.GetValue<string>())).ToList();
            var down = (Item.Why["held_back_by"] as JsonArray ?? []).Select(x => Criterion(x?.GetValue<string>())).ToList();
            var imputed = Item.Components.OfType<JsonObject>().Where(c => c["imputed"]?.GetValue<bool>() == true).Select(c => Criterion(c["criterion"]?.GetValue<string>())).ToList();
            return $"Dinaikkan: {(up.Count == 0 ? "—" : string.Join(", ", up))} · Ditahan: {(down.Count == 0 ? "—" : string.Join(", ", down))}"
                + (imputed.Count == 0 ? string.Empty : $" · data hilang diisi nilai tengah: {string.Join(", ", imputed)}");
        }
    }

    public static string Criterion(string? id) => id switch
    {
        "technical_severity" => "severity teknis",
        "exploitation_evidence" => "bukti eksploitasi",
        "asset_criticality" => "kekritisan aset",
        "evidence_confidence" => "keyakinan bukti",
        _ => id ?? "—",
    };
}

public sealed record KbSourceCardViewModel(KbSourceView Source, bool Offline)
{
    public string SourceId => Source.SourceId;
    public string Title => Source.Title;
    public string Version => Source.ActiveVersion ?? "Belum dimuat";
    public string License => Source.License;
    public string Counts => Source.DocCount is { } d ? $"{d} dokumen · {Source.ChunkCount} potongan" + (Source.SupersededVersions > 0 ? $" · {Source.SupersededVersions} versi lama" : string.Empty) : "—";
    public bool Loaded => Source.ActiveVersion is not null;

    public string Age => Source.IngestedAt is { } at
        ? $"Dimuat {(int)Math.Max(0, (DateTimeOffset.UtcNow - at).TotalDays)} hari lalu"
        : "Umur: tidak ada";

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
            "queued" => "Dalam antrean engine",
            "analyzing" => "Model menganalisis (pengambilan rujukan, keluaran terstruktur, pemeriksaan dasar bukti)",
            "narrating" => "Model menyusun ringkasan",
            "reading" => "Membaca dan memotong dokumen",
            "indexing" => "Membangun indeks pencarian",
            _ => p.Stage,
        };
        return p.Total is { } total and > 1 ? $"{label} · {p.Done}/{total}" : label + "…";
    }
}
