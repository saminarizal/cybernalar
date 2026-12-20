// Beberapa nilai awal ditulis langsung ke field agar handler perubahan (kueri ulang) tidak terpicu saat pemuatan.
#pragma warning disable MVVMTK0034
using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Services;
using CyberNalar.Domain.Assets;
using CyberNalar.Domain.Authorizations;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Desktop.ViewModels.Dialogs;

public sealed record AuthorizationOption(AssessmentAuthorization Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record AssetOption(Asset? Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record KindOption(ScopePatternKind Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Dialog aturan cakupan. Jenis pola dibatasi sesuai jenis aset yang dipilih.</summary>
public sealed partial class ScopeRuleDialogViewModel : DialogViewModel
{
    private static readonly AssetOption AnyAsset = new(null, "Semua aset di proyek");
    private readonly ScopeService _scopes;
    private readonly string _projectId;

    public ScopeRuleDialogViewModel(ScopeService scopes, string projectId, IReadOnlyList<AssessmentAuthorization> activeAuthorizations, IReadOnlyList<Asset> assets)
    {
        ArgumentNullException.ThrowIfNull(activeAuthorizations);
        ArgumentNullException.ThrowIfNull(assets);
        _scopes = scopes;
        _projectId = projectId;
        Authorizations = activeAuthorizations.Select(a => new AuthorizationOption(a, $"{a.Grantor} · s.d. {a.ValidUntil:d MMM yyyy}")).ToList();
        Assets = [AnyAsset, .. assets.Select(a => new AssetOption(a, $"{a.Name} ({AssessmentCapabilityCatalog.Label(a.Type)})"))];
        _selectedAuthorization = Authorizations.Count > 0 ? Authorizations[0] : null;
        _selectedAsset = AnyAsset;
        _selectedKind = Kinds[0];
    }

    public override string Title => "Tambah aturan cakupan";
    public override string ConfirmText => "Tambah";

    public IReadOnlyList<AuthorizationOption> Authorizations { get; }
    public IReadOnlyList<AssetOption> Assets { get; }

    public IReadOnlyList<KindOption> Kinds =>
        (SelectedAsset?.Value is { } asset ? AssessmentCapabilityCatalog.PatternKindsFor(asset.Type) : Enum.GetValues<ScopePatternKind>())
        .Select(k => new KindOption(k, KindLabel(k))).ToList();

    [ObservableProperty] private AuthorizationOption? _selectedAuthorization;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Kinds))]
    private AssetOption? _selectedAsset;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PatternHint))]
    private KindOption? _selectedKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInclude))]
    private bool _isExclude;

    public bool IsInclude
    {
        get => !IsExclude;
        set => IsExclude = !value;
    }
    [ObservableProperty] private string _pattern = string.Empty;
    [ObservableProperty] private string _note = string.Empty;

    public bool HasAuthorization => Authorizations.Count > 0;

    public string PatternHint => SelectedKind?.Value switch
    {
        ScopePatternKind.PathGlob => "Relatif terhadap akar aset: src/**, config/*.yaml",
        ScopePatternKind.UrlPrefix => "https://staging.portal.example.ac.id/api/",
        ScopePatternKind.Host => "staging.portal.example.ac.id",
        ScopePatternKind.Package => "pkg:pypi/django atau pkg:npm/*",
        ScopePatternKind.ArtifactHash => "SHA-256 artefak, 64 karakter heksadesimal",
        _ => string.Empty,
    };

    partial void OnSelectedAssetChanged(AssetOption? value) => SelectedKind = Kinds.FirstOrDefault();

    protected override async Task<bool> OnConfirmAsync()
    {
        if (SelectedAuthorization is null)
        {
            Error = "Tidak ada otorisasi aktif. Catat otorisasi terlebih dahulu.";
            return false;
        }
        if (SelectedKind is null)
        {
            Error = "Pilih jenis pola.";
            return false;
        }
        await _scopes.AddAsync(new AddScopeRuleCommand(_projectId, SelectedAuthorization.Value.Id, SelectedAsset?.Value?.Id,
            IsExclude ? ScopeRuleType.Exclude : ScopeRuleType.Include, SelectedKind.Value, Pattern, Note)).ConfigureAwait(true);
        return true;
    }

    public static string KindLabel(ScopePatternKind kind) => kind switch
    {
        ScopePatternKind.PathGlob => "Pola path (glob)",
        ScopePatternKind.UrlPrefix => "Prefiks URL",
        ScopePatternKind.Host => "Host",
        ScopePatternKind.Package => "Paket (purl)",
        _ => "Hash artefak",
    };
}
