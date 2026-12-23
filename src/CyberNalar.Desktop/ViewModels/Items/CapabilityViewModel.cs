using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Satu kemampuan asesmen untuk jenis aset, dengan status importer yang jujur.</summary>
public sealed record CapabilityViewModel(AssessmentCapability Capability)
{
    public string Type => AssessmentTypeNames.Label(Capability.Type);
    public string Formats => string.Join(" · ", Capability.InputFormats);
    public string Note => Capability.Note;
    public string StatusText => Capability.Status == ImporterStatus.Available ? "Importer available" : "Importer: next phase";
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
        AssetType.SourceRepository => "Repository URL or local path, e.g. git.example.edu/it-office/portal",
        AssetType.WebApplication => "Full URL, e.g. https://staging.portal.example.edu/",
        AssetType.Api => "API base URL, e.g. https://api.example.edu/v1/",
        AssetType.DependencyManifest => "Manifest path, e.g. requirements.txt or package-lock.json",
        AssetType.DesktopArtifact => "Installer or binary file name, e.g. CashierSetup-2.4.msi",
        _ => "Configuration file or folder path",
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
