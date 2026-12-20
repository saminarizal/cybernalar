using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Desktop.ViewModels.Findings;

/// <summary>Satu hasil mentah alat pembentuk temuan, untuk tinjauan bukti.</summary>
public sealed record RawResultViewModel(RawResultView Raw)
{
    public string Header => $"{Raw.Tool ?? "Alat"} · {Raw.RuleId ?? "tanpa aturan"}";
    public string Source => $"{Path.GetFileName(Raw.SourceFile)} · sha256 {Labels.ShortHash(Raw.SourceSha256)} · {Raw.JsonPointer}";
    public string Reported => $"Dilaporkan: {Raw.ReportedLevel ?? "—"} → {Labels.ForSeverity(Raw.ReportedSeverity).Text}" + (Raw.ReportedConfidence is { } c ? $" · keyakinan alat {c}" : string.Empty);
    public string? Location => Raw.Location;
    public bool HasLocation => !string.IsNullOrEmpty(Raw.Location);
    public string? Message => Raw.Message;
    public bool HasMessage => !string.IsNullOrEmpty(Raw.Message);
    public string? Snippet => Raw.Snippet;
    public bool HasSnippet => !string.IsNullOrEmpty(Raw.Snippet);
    public string? Package => Raw.Package;
    public bool HasPackage => Raw.Package is not null;
    public string? Web => Raw.WebRequest;
    public bool HasWeb => Raw.WebRequest is not null;
    public string Ids => string.Join(", ", Raw.VulnIds.Concat(Raw.CweIds.Select(c => $"CWE-{c}")));
    public bool HasIds => Raw.VulnIds.Count + Raw.CweIds.Count > 0;
    public string Correlation => Raw.CorrelationRule switch
    {
        "primary" => "Hasil utama",
        "location_cwe" => "Dikorelasikan: lokasi + CWE sama",
        "package_vuln" => "Dikorelasikan: paket + ID kerentanan sama",
        "alert_instance" => "Dikorelasikan: alert yang sama",
        "manual" => "Ditautkan analis",
        _ => Raw.CorrelationRule,
    };
    public bool SecretMasked => Raw.SecretMasked;
    public string Imported => Raw.ImportedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"));
}

public sealed record DecisionViewModel(ValidationDecisionView Decision)
{
    public string StatusText => Labels.ForValidation(Decision.Status).Text;
    public string StatusTone => Labels.ForValidation(Decision.Status).Tone;
    public string StatusIcon => Labels.ForValidation(Decision.Status).Icon;
    public string Reason => Decision.Reason;
    public string Meta => $"{Decision.DecidedBy} · {Decision.DecidedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"))} · {Decision.EvidenceCount} bukti"
        + (Decision.DuplicateOfKey is { } k ? $" · duplikat dari {k}" : string.Empty)
        + (Decision.DecisionOwner is { } o ? $" · diputuskan {o}" : string.Empty)
        + (Decision.ReviewOn is { } r ? $" · tinjau ulang {r.ToString("d MMM yyyy", CultureInfo.GetCultureInfo("id-ID"))}" : string.Empty);
}

public sealed record HistoryEntryViewModel(FindingHistoryEntry Entry)
{
    public string Title => Entry.Title;
    public string? Detail => Entry.Detail;
    public string Meta => $"{Entry.At.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"))}" + (Entry.Actor is { } a ? $" · {a}" : string.Empty);
    public string Icon => Entry.Kind switch
    {
        FindingHistoryKind.Detected => "download",
        FindingHistoryKind.Correlated => "link",
        FindingHistoryKind.Validation => "check-circle",
        _ => "file-text",
    };
}

/// <summary>Bukti yang dapat dirujuk keputusan validasi.</summary>
public sealed partial class EvidenceChoiceViewModel(EvidenceItemViewModel item) : ViewModelBase
{
    public EvidenceItemViewModel Item { get; } = item;
    public string Label => $"{Item.TypeText} · {Item.Origin}: {Item.Summary}";

    [ObservableProperty] private bool _isSelected;
}

public sealed record StatusChoice(ValidationStatus Status)
{
    public override string ToString() => ValidationPolicy.Label(Status);
}

public sealed record DuplicateChoice(string FindingId, string Label)
{
    public override string ToString() => Label;
}
