using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record DomainOption(AssessmentDomain Value)
{
    public string Label => Labels.ForDomain(Value);

    public override string ToString() => Label;
}

public sealed partial class ScopeChoiceViewModel(ScopeRule rule, bool isSelected) : ViewModelBase
{
    [ObservableProperty]
    private bool _isSelected = isSelected;

    public ScopeRule Rule { get; } = rule;
    public string Text => $"{(Rule.RuleType == ScopeRuleType.Include ? "Termasuk" : "Kecuali")} · {Rule.Pattern}";
}

/// <summary>
/// Layar "Asesmen baru": nama, domain, tujuan, dan aturan cakupan. Impor hasil alat dan analisis AI
/// belum tersedia pada fase ini, jadi asesmen dibuat sebagai draf dan formulir mengatakannya.
/// </summary>
public sealed partial class AssessmentEditorViewModel(
    AssessmentService assessments,
    IProjectRepository projects,
    IScopeRuleRepository scopes,
    IAuthorizationRepository authorizations,
    IClock clock,
    INavigationService navigation,
    UiErrorHandler errors) : PageViewModel
{
    public override string Title => "Asesmen baru";
    public override string NavKey => "assessments";

    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public IReadOnlyList<DomainOption> Domains { get; } = Enum.GetValues<AssessmentDomain>().Select(d => new DomainOption(d)).ToList();
    public ObservableCollection<ScopeChoiceViewModel> ScopeChoices { get; } = [];

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] private DomainOption? _selectedDomain;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _purpose = string.Empty;
    [ObservableProperty] private bool _isVerification;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string? _nameError;
    [ObservableProperty] private string? _projectError;
    [ObservableProperty] private string? _authorizationNote;

    public bool HasScopeRules => ScopeChoices.Count > 0;

    protected override async Task OnLoadAsync(object? parameter)
    {
        SelectedDomain ??= Domains[0];
        ProjectOptions.Clear();
        foreach (var p in await projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        SelectedProject = ProjectOptions.FirstOrDefault(o => o.Id == parameter as string) ?? ProjectOptions.FirstOrDefault();
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value) => _ = RefreshProjectContextAsync();

    partial void OnSelectedDomainChanged(DomainOption? value) => _ = RefreshProjectContextAsync();

    private async Task RefreshProjectContextAsync()
    {
        ScopeChoices.Clear();
        AuthorizationNote = null;
        if (SelectedProject?.Id is not { } projectId)
        {
            OnPropertyChanged(nameof(HasScopeRules));
            return;
        }
        foreach (var r in await scopes.ListByProjectAsync(projectId).ConfigureAwait(true))
        {
            ScopeChoices.Add(new ScopeChoiceViewModel(r, true));
        }
        OnPropertyChanged(nameof(HasScopeRules));
        var today = clock.Today;
        var auths = await authorizations.ListByProjectAsync(projectId).ConfigureAwait(true);
        if (SelectedDomain is { } domain && !auths.Any(a => a.Allows(domain.Value, today)))
        {
            AuthorizationNote = $"Tidak ada otorisasi aktif yang mengizinkan {domain.Label} hari ini. Catat otorisasi di halaman proyek terlebih dahulu.";
        }
    }

    [RelayCommand]
    private Task CancelAsync() => navigation.GoBackAsync();

    [RelayCommand]
    private async Task SaveAsync()
    {
        NameError = string.IsNullOrWhiteSpace(Name) ? "Nama asesmen wajib diisi." : null;
        ProjectError = SelectedProject?.Id is null ? "Pilih proyek aktif." : null;
        if (NameError is not null || ProjectError is not null || SelectedDomain is null)
        {
            return;
        }
        IsSaving = true;
        try
        {
            var projectId = SelectedProject!.Id!;
            var ok = await errors.RunAsync(() => assessments.CreateAsync(new CreateAssessmentCommand(projectId, Name, SelectedDomain.Value, Purpose, IsVerification,
                ScopeChoices.Where(c => c.IsSelected).Select(c => c.Rule.Id).ToList())), "Asesmen tersimpan sebagai draf.").ConfigureAwait(true);
            if (ok)
            {
                await navigation.NavigateAsync<AssessmentHistoryViewModel>(projectId).ConfigureAwait(true);
            }
        }
        finally
        {
            IsSaving = false;
        }
    }
}
