using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Baris temuan. Status validasi (hasil terverifikasi) dan hipotesis AI ditampilkan terpisah.</summary>
public sealed record FindingItemViewModel(FindingListItem Item)
{
    public string Id => Item.Id;
    public string Key => Item.DisplayKey;
    public string Title => Item.Title;
    public string Location => Item.PrimaryLocation ?? "—";
    public string Cwe => Item.Cwe.Length == 0 ? "—" : Item.Cwe;
    public string Tools => Item.Tools;
    public string SeverityText => Labels.ForSeverity(Item.Severity).Text;
    public string SeverityTone => Labels.ForSeverity(Item.Severity).Tone;
    public string ValidationText => Labels.ForValidation(Item.Validation).Text;
    public string ValidationTone => Labels.ForValidation(Item.Validation).Tone;
    public string ValidationIcon => Labels.ForValidation(Item.Validation).Icon;
    public string HypothesisText => Labels.ForHypothesis(Item.Hypothesis);
    public bool HasHypothesis => Item.Hypothesis is not null;
    public string Risk => Item.PriorityScore?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Pembeda hasil alat dan keputusan analis (ADR-0019 §6).</summary>
    public string OriginText => Item.IsHumanValidated
        ? (Item.DuplicateOfKey is { } primary ? $"Analyst decision · duplicate of {primary}" : "Analyst decision")
        : "Tool result · undecided";

    public string Confidence => Item.ReportedConfidence switch
    {
        "high" => "Tool confidence: high",
        "medium" => "Tool confidence: medium",
        "low" => "Tool confidence: low",
        _ => "Tool confidence: —",
    };

    public string Priority => Item.PriorityScore is { } score
        ? $"priority rank {Item.PriorityRank} (score {score.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}, {MethodLabel(Item.PriorityMethod)})"
        : "priority not calculated yet";

    private static string MethodLabel(string? method) => method switch
    {
        "topsis" => "TOPSIS",
        "prio_v1" => "prio-v1",
        "severity_only" => "severity only",
        _ => "unknown method",
    };

    // DEF-QA-04: label dari status domain, bukan kode basis data (kode 0.1 lama tidak lagi dipakai sejak migrasi 0004).
    public string Remediation => Item.RemediationStatus is null
        ? "No remediation tasks yet"
        : RemediationWorkflow.FromCode(Item.RemediationStatus) is { } status
            ? $"Remediation: {RemediationWorkflow.Label(status).ToLowerInvariant()}"
            : "Remediation: status not recognized";

    public string Context => string.Join(" · ", new[] { Item.DisplayKey, Item.AssetName, Item.SourceCount > 1 ? $"{Item.SourceCount} reports" : null }.Where(x => !string.IsNullOrEmpty(x)));
}

public sealed record SeverityFilterOption(Severity? Value, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<SeverityFilterOption> All { get; } =
    [
        new(null, "All severities"),
        .. new[] { Severity.Critical, Severity.High, Severity.Medium, Severity.Low, Severity.Info }.Select(s => new SeverityFilterOption(s, Labels.ForSeverity(s).Text)),
    ];
}

public sealed record ValidationFilterOption(ValidationStatus? Value, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<ValidationFilterOption> All { get; } =
    [
        new(null, "All validation statuses"),
        .. Enum.GetValues<ValidationStatus>().Select(s => new ValidationFilterOption(s, Labels.ForValidation(s).Text)),
    ];
}
