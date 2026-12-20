using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Services;
using CyberNalar.Domain.Assets;

namespace CyberNalar.Desktop.ViewModels.Dialogs;

/// <summary>Dialog pendaftaran aset dengan pratinjau kemampuan asesmen untuk jenis yang dipilih.</summary>
public sealed partial class AssetDialogViewModel(AssetService assets, string projectId) : DialogViewModel
{
    public override string Title => "Daftarkan aset";
    public override string ConfirmText => "Daftarkan";

    public IReadOnlyList<AssetTypeOption> Types => AssetTypeOption.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Capabilities), nameof(IsDesktopArtifact), nameof(LocatorHint))]
    private AssetTypeOption _selectedType = AssetTypeOption.All[0];

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _locator = string.Empty;
    [ObservableProperty] private string _artifactSha256 = string.Empty;
    [ObservableProperty] private string _description = string.Empty;

    public IReadOnlyList<CapabilityViewModel> Capabilities => CapabilityViewModel.For(SelectedType.Type);
    public bool IsDesktopArtifact => SelectedType.Type == AssetType.DesktopArtifact;
    public string LocatorHint => SelectedType.LocatorHint;

    protected override async Task<bool> OnConfirmAsync()
    {
        await assets.RegisterAsync(new RegisterAssetCommand(projectId, SelectedType.Type, Name, Locator, IsDesktopArtifact ? ArtifactSha256 : null, Description)).ConfigureAwait(true);
        return true;
    }
}
