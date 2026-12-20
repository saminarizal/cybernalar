using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Satu kemampuan asesmen untuk jenis aset, dengan status importer yang jujur.</summary>
public sealed record CapabilityViewModel(AssessmentCapability Capability)
{
    public string Type => AssessmentTypeNames.Label(Capability.Type);
    public string Formats => string.Join(" · ", Capability.InputFormats);
    public string Note => Capability.Note;
    public string StatusText => Capability.Status == ImporterStatus.Available ? "Importer tersedia" : "Importer: fase berikutnya";
    public string StatusTone => Capability.Status == ImporterStatus.Available ? "success" : "neutral";

    public static IReadOnlyList<CapabilityViewModel> For(AssetType type) => AssessmentCapabilityCatalog.For(type).Select(c => new CapabilityViewModel(c)).ToList();
}

public sealed record AssetTypeOption(AssetType Type)
{
    public string Label => AssessmentCapabilityCatalog.Label(Type);
    public string Icon => Type switch
    {
        AssetType.SourceRepository => "code",
        AssetType.WebApplication => "link",
        AssetType.Api => "plug",
        AssetType.DependencyManifest => "layers",
        AssetType.DesktopArtifact => "cpu",
        _ => "sliders",
    };
    public string LocatorHint => Type switch
    {
        AssetType.SourceRepository => "URL repositori atau path lokal, mis. git.example.ac.id/biro-ti/portal",
        AssetType.WebApplication => "URL lengkap, mis. https://staging.portal.example.ac.id/",
        AssetType.Api => "URL dasar API, mis. https://api.example.ac.id/v1/",
        AssetType.DependencyManifest => "Path manifest, mis. requirements.txt atau package-lock.json",
        AssetType.DesktopArtifact => "Nama berkas installer atau biner, mis. KasirSetup-2.4.msi",
        _ => "Path berkas atau folder konfigurasi",
    };

    public override string ToString() => Label;

    public static IReadOnlyList<AssetTypeOption> All { get; } = Enum.GetValues<AssetType>().Select(t => new AssetTypeOption(t)).ToList();
}

public sealed record AssetItemViewModel(Asset Asset)
{
    public string Name => Asset.Name;
    public string Locator => Asset.Locator;
    public string TypeLabel => AssessmentCapabilityCatalog.Label(Asset.Type);
    public string Icon => new AssetTypeOption(Asset.Type).Icon;
    public string? Hash => Asset.ArtifactSha256 is null ? null : $"sha256 {Labels.ShortHash(Asset.ArtifactSha256)}";
    public IReadOnlyList<CapabilityViewModel> Capabilities { get; } = CapabilityViewModel.For(Asset.Type);
}
