using System.Globalization;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Desktop.ViewModels;

public sealed record EvidenceItemViewModel(EvidenceItem Item)
{
    public string Id => Item.Id;
    public string FindingId => Item.FindingId;
    public string FindingTitle => Item.FindingTitle;
    public string TypeText => Labels.ForEvidence(Item.Type);
    public string Origin => Item.Origin == EvidenceOrigin.Import ? "Dari impor" : "Ditambahkan analis";
    public string Summary => Item.Summary ?? "—";
    public string Hash => Labels.ShortHash(Item.Sha256);
    public string Size => Labels.Bytes(Item.SizeBytes);
    public bool IsSensitive => Item.IsSensitive;
    public bool CanVerify => Item.Sha256 is not null;
    public string IntegrityText => Labels.ForIntegrity(Item.Integrity).Text;
    public string IntegrityTone => Labels.ForIntegrity(Item.Integrity).Tone;
    public string Created => Item.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"));
}

public sealed record EvidenceTypeOption(EvidenceType? Value, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<EvidenceTypeOption> All { get; } =
    [
        new(null, "Semua jenis"),
        .. Enum.GetValues<EvidenceType>().Select(t => new EvidenceTypeOption(t, Labels.ForEvidence(t))),
    ];
}
