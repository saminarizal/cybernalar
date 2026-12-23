using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>Layar "New project": identitas proyek dan otorisasi asesmen pertama (wajib).</summary>
public sealed partial class ProjectEditorViewModel : PageViewModel
{
    private readonly ProjectService _projects;
    private readonly INavigationService _navigation;
    private readonly FilePickerService _picker;
    private readonly UiErrorHandler _errors;

    public ProjectEditorViewModel(ProjectService projects, INavigationService navigation, FilePickerService picker, UiErrorHandler errors, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _projects = projects;
        _navigation = navigation;
        _picker = picker;
        _errors = errors;
        var today = clock.Today.ToDateTime(TimeOnly.MinValue);
        _validFrom = today;
        _validUntil = today.AddDays(30);
    }

    public override string Title => "New project";
    public override string NavKey => "projects";

    public List<AssessmentTypeOption> Types { get; } = AssessmentTypeOption.All(Domain.Assessments.AssessmentType.Sast);

    public IReadOnlyList<AssetTypeOption> AssetTypes => AssetTypeOption.All;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _assetOwner = string.Empty;
    [ObservableProperty] private string _purpose = string.Empty;
    [ObservableProperty] private string _grantor = string.Empty;
    [ObservableProperty] private DateTime? _validFrom;
    [ObservableProperty] private DateTime? _validUntil;
    [ObservableProperty] private string? _documentPath;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocatorHint))]
    private AssetTypeOption _selectedAssetType = AssetTypeOption.All[0];

    [ObservableProperty] private string _assetLocator = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _confirmed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isSaving;

    [ObservableProperty] private string? _locatorError;

    public string LocatorHint => SelectedAssetType.LocatorHint;

    [ObservableProperty] private string? _nameError;
    [ObservableProperty] private string? _ownerError;
    [ObservableProperty] private string? _grantorError;
    [ObservableProperty] private string? _dateError;
    [ObservableProperty] private string? _typesError;

    public string DocumentLabel => DocumentPath is null ? "No documents attached yet (optional)" : Path.GetFileName(DocumentPath);

    partial void OnDocumentPathChanged(string? value) => OnPropertyChanged(nameof(DocumentLabel));

    protected override Task OnLoadAsync(object? parameter) => Task.CompletedTask;

    [RelayCommand]
    private async Task AttachDocumentAsync()
    {
        var path = await _picker.PickFileAsync("Choose permission document", [FilePickerService.Pdf, FilePickerService.Any]).ConfigureAwait(true);
        if (path is not null)
        {
            DocumentPath = path;
        }
    }

    [RelayCommand]
    private void RemoveDocument() => DocumentPath = null;

    [RelayCommand]
    private Task CancelAsync() => _navigation.GoBackAsync();

    private bool CanSave() => Confirmed && !IsSaving;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (!Validate())
        {
            return;
        }
        IsSaving = true;
        try
        {
            string? createdId = null;
            var ok = await _errors.RunAsync(async () =>
            {
                var project = await _projects.CreateAsync(new CreateProjectCommand(
                    Name, AssetOwner, Purpose, Grantor,
                    DateOnly.FromDateTime(ValidFrom!.Value), DateOnly.FromDateTime(ValidUntil!.Value),
                    Types.Where(t => t.IsSelected).Select(t => t.Type).ToList(), DocumentPath, Confirmed,
                    new InitialAsset(SelectedAssetType.Type, AssetName(AssetLocator), AssetLocator))).ConfigureAwait(true);
                createdId = project.Id;
            }, "The project and its authorization have been saved.").ConfigureAwait(true);
            if (ok && createdId is not null)
            {
                await _navigation.NavigateAsync<ProjectDetailViewModel>(new ProjectDetailArgs(createdId, ProjectTab.Assets)).ConfigureAwait(true);
            }
        }
        finally
        {
            IsSaving = false;
        }
    }

    internal bool Validate()
    {
        NameError = string.IsNullOrWhiteSpace(Name) ? "Project name is required." : null;
        OwnerError = string.IsNullOrWhiteSpace(AssetOwner) ? "Asset owner is required." : null;
        GrantorError = string.IsNullOrWhiteSpace(Grantor) ? "The permission grantor is required." : null;
        DateError = ValidFrom is null || ValidUntil is null ? "Enter the permission start and end dates."
            : ValidUntil < ValidFrom ? "The end date cannot be before the start date." : null;
        LocatorError = string.IsNullOrWhiteSpace(AssetLocator) ? "Asset location is required." : null;
        TypesError = Types.Any(t => t.IsSelected) ? null : "Choose at least one permitted assessment type.";
        return NameError is null && OwnerError is null && GrantorError is null && DateError is null && TypesError is null && LocatorError is null;
    }

    /// <summary>Nama aset diturunkan dari segmen terakhir lokasinya (mis. "portal-akademik").</summary>
    internal static string AssetName(string locator)
    {
        var trimmed = locator.Trim().TrimEnd('/', '\\');
        var cut = trimmed.LastIndexOfAny(['/', '\\']);
        var name = cut >= 0 && cut < trimmed.Length - 1 ? trimmed[(cut + 1)..] : trimmed;
        return name.Length > 160 ? name[..160] : name;
    }
}
