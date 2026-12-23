using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Dialogs;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Authorizations;
using CyberNalar.Domain.Projects;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Desktop.ViewModels.Pages;

public enum ProjectTab
{
    Overview,
    Assets,
    Scope,
    Authorizations,
    Assessments,
}

public sealed record ProjectDetailArgs(string ProjectId, ProjectTab Tab);

public sealed record AuthorizationItemViewModel(AssessmentAuthorization Authorization, DateOnly Today)
{
    public string Grantor => Authorization.Grantor;
    public string Period => $"{Authorization.ValidFrom:d MMM yyyy} – {Authorization.ValidUntil:d MMM yyyy}";
    public string Types => string.Join(", ", Authorization.AssessmentTypes.Order().Select(AssessmentTypeNames.Label));
    public string Document => Authorization.DocumentSha256 is null ? "No document" : $"Document · sha256 {Labels.ShortHash(Authorization.DocumentSha256)}";
    public bool CanRevoke => !Authorization.IsRevoked && Authorization.ValidUntil >= Today;
    public (string Text, string Tone) Status => Authorization.IsRevoked ? ("Revoked", "neutral")
        : Authorization.IsActiveOn(Today) ? (Authorization.DaysRemaining(Today) <= 7 ? ($"Expires in {Counted.Of(Authorization.DaysRemaining(Today), "day")}", "warning") : ("Valid", "success"))
        : Authorization.ValidFrom > Today ? ("Not yet in effect", "info") : ("Expired", "error");
    public string StatusText => Status.Text;
    public string StatusTone => Status.Tone;
}

public sealed record ScopeRuleItemViewModel(ScopeRule Rule, string AssetName)
{
    public string RuleText => Rule.RuleType == ScopeRuleType.Include ? "Included" : "Except";
    public string RuleTone => Rule.RuleType == ScopeRuleType.Include ? "success" : "error";
    public string Kind => ScopeRuleDialogViewModel.KindLabel(Rule.Kind);
    public string Pattern => Rule.Pattern;
    public string? Note => Rule.Note;
}

/// <summary>Halaman proyek: ringkasan, aset dan kemampuan asesmennya, cakupan, otorisasi, dan riwayat asesmen.</summary>
public sealed partial class ProjectDetailViewModel(
    ProjectService projects,
    AssetService assets,
    ScopeService scopes,
    IAuthorizationRepository authorizations,
    IAssetRepository assetRepository,
    IScopeRuleRepository scopeRepository,
    IAssessmentRepository assessmentRepository,
    IClock clock,
    DialogService dialogs,
    FilePickerService picker,
    UiErrorHandler errors,
    INavigationService navigation) : PageViewModel
{
    private string _projectId = string.Empty;

    public override string Title => Project?.Name ?? "Project";
    public override string NavKey => "projects";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IsArchived), nameof(CanEdit))]
    private Project? _project;

    [ObservableProperty] private ProjectTab _selectedTab;
    [ObservableProperty] private string _editName = string.Empty;
    [ObservableProperty] private string _editOwner = string.Empty;
    [ObservableProperty] private string _editPurpose = string.Empty;

    public bool IsArchived => Project?.IsArchived == true;
    public bool CanEdit => Project is { IsArchived: false };
    public int SelectedTabIndex { get => (int)SelectedTab; set => SelectedTab = (ProjectTab)value; }

    public ObservableCollection<AssetItemViewModel> Assets { get; } = [];
    public ObservableCollection<ScopeRuleItemViewModel> ScopeRules { get; } = [];
    public ObservableCollection<AuthorizationItemViewModel> Authorizations { get; } = [];
    public ObservableCollection<AssessmentItemViewModel> Assessments { get; } = [];

    public AuthorizationItemViewModel? ActiveAuthorization => Authorizations.FirstOrDefault(a => a.Authorization.IsActiveOn(clock.Today));

    partial void OnSelectedTabChanged(ProjectTab value) => OnPropertyChanged(nameof(SelectedTabIndex));

    protected override async Task OnLoadAsync(object? parameter)
    {
        if (parameter is ProjectDetailArgs args)
        {
            _projectId = args.ProjectId;
            SelectedTab = args.Tab;
        }
        await ReloadAsync().ConfigureAwait(true);
    }

    private async Task ReloadAsync()
    {
        Project = await projects.RequireAsync(_projectId).ConfigureAwait(true);
        EditName = Project.Name;
        EditOwner = Project.AssetOwner;
        EditPurpose = Project.Purpose ?? string.Empty;
        var today = clock.Today;
        var assetList = await assetRepository.ListByProjectAsync(_projectId).ConfigureAwait(true);
        Assets.Clear();
        foreach (var a in assetList)
        {
            Assets.Add(new AssetItemViewModel(a));
        }
        Authorizations.Clear();
        foreach (var a in await authorizations.ListByProjectAsync(_projectId).ConfigureAwait(true))
        {
            Authorizations.Add(new AuthorizationItemViewModel(a, today));
        }
        ScopeRules.Clear();
        foreach (var r in await scopeRepository.ListByProjectAsync(_projectId).ConfigureAwait(true))
        {
            ScopeRules.Add(new ScopeRuleItemViewModel(r, assetList.FirstOrDefault(a => a.Id == r.AssetId)?.Name ?? "All assets"));
        }
        Assessments.Clear();
        foreach (var s in await assessmentRepository.ListAsync(_projectId).ConfigureAwait(true))
        {
            Assessments.Add(new AssessmentItemViewModel(s));
        }
        OnPropertyChanged(nameof(ActiveAuthorization));
    }

    [RelayCommand]
    private async Task SaveDetailsAsync()
    {
        if (await errors.RunAsync(() => projects.UpdateAsync(_projectId, EditName, EditOwner, EditPurpose), "Project details saved.").ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task ArchiveAsync()
    {
        if (!await dialogs.ConfirmAsync("Archive project?", "Archived projects cannot receive new assets, scope, or assessments. The data and its history are kept.", "Archive", destructive: true).ConfigureAwait(true))
        {
            return;
        }
        if (await errors.RunAsync(() => projects.ArchiveAsync(_projectId), "Project archived.").ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task AddAssetAsync()
    {
        if (await dialogs.ShowAsync(new AssetDialogViewModel(assets, _projectId)).ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RemoveAssetAsync(AssetItemViewModel? item)
    {
        if (item is null || !await dialogs.ConfirmAsync("Delete asset?", $"Asset \"{item.Name}\" will be deleted. Scope rules that refer to it will apply to all assets.", "Delete", destructive: true).ConfigureAwait(true))
        {
            return;
        }
        if (await errors.RunAsync(() => assets.RemoveAsync(item.Asset.Id), "Asset deleted.").ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task AddScopeRuleAsync()
    {
        var active = Authorizations.Where(a => a.Authorization.IsActiveOn(clock.Today)).Select(a => a.Authorization).ToList();
        if (await dialogs.ShowAsync(new ScopeRuleDialogViewModel(scopes, _projectId, active, Assets.Select(a => a.Asset).ToList())).ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RemoveScopeRuleAsync(ScopeRuleItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }
        if (await errors.RunAsync(() => scopes.RemoveAsync(item.Rule), "Scope rule deleted.").ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task AddAuthorizationAsync()
    {
        if (await dialogs.ShowAsync(new AuthorizationDialogViewModel(projects, picker, _projectId, clock.Today)).ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RevokeAuthorizationAsync(AuthorizationItemViewModel? item)
    {
        if (item is null || !await dialogs.ConfirmAsync("Revoke authorization?", "New imports and assessments under this authorization will be rejected. This action is recorded in the audit log and cannot be undone.", "Revoke", destructive: true).ConfigureAwait(true))
        {
            return;
        }
        if (await errors.RunAsync(() => projects.RevokeAuthorizationAsync(item.Authorization.Id), "Authorization revoked.").ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private Task NewAssessmentAsync() => navigation.NavigateAsync<AssessmentEditorViewModel>(_projectId);

    [RelayCommand]
    private Task OpenFindingsAsync() => navigation.NavigateAsync<FindingsViewModel>(_projectId);
}
