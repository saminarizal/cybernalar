using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Findings;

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
    public string Risk => Item.RiskScore?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Pembeda hasil alat dan keputusan analis (ADR-0019 §6).</summary>
    public string OriginText => Item.IsHumanValidated
        ? (Item.DuplicateOfKey is { } primary ? $"Keputusan analis · duplikat {primary}" : "Keputusan analis")
        : "Hasil alat · belum diputuskan";

    public string Confidence => Item.ReportedConfidence switch
    {
        "high" => "Keyakinan alat: tinggi",
        "medium" => "Keyakinan alat: sedang",
        "low" => "Keyakinan alat: rendah",
        _ => "Keyakinan alat: —",
    };

    public string Priority => Item.RiskScore is { } score
        ? $"skor prioritas {score}"
        : "skor prioritas belum dihitung (prio-v1 direncanakan)";

    public string Remediation => Item.RemediationStatus switch
    {
        null => "Belum ada tugas remediasi",
        "open" => "Remediasi: terbuka",
        "in_progress" => "Remediasi: dikerjakan",
        "ready_for_verification" => "Remediasi: siap diverifikasi",
        "verified" => "Remediasi: terverifikasi",
        "risk_accepted" => "Remediasi: risiko diterima",
        "reopened" => "Remediasi: dibuka ulang",
        _ => Item.RemediationStatus,
    };

    public string Context => string.Join(" · ", new[] { Item.DisplayKey, Item.AssetName, Item.SourceCount > 1 ? $"{Item.SourceCount} laporan" : null }.Where(x => !string.IsNullOrEmpty(x)));
}

public sealed record SeverityFilterOption(Severity? Value, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<SeverityFilterOption> All { get; } =
    [
        new(null, "Semua severity"),
        .. new[] { Severity.Critical, Severity.High, Severity.Medium, Severity.Low, Severity.Info }.Select(s => new SeverityFilterOption(s, Labels.ForSeverity(s).Text)),
    ];
}

public sealed record ValidationFilterOption(ValidationStatus? Value, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<ValidationFilterOption> All { get; } =
    [
        new(null, "Semua status validasi"),
        .. Enum.GetValues<ValidationStatus>().Select(s => new ValidationFilterOption(s, Labels.ForValidation(s).Text)),
    ];
}
