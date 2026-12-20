using System.Collections.ObjectModel;
// Nilai awal filter ditulis langsung ke field agar kueri tidak dijalankan dua kali saat pemuatan.
#pragma warning disable MVVMTK0034
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>Semua bukti di workspace, dengan verifikasi hash. Bukti baru ditambahkan dari halaman temuan.</summary>
public sealed partial class EvidenceViewModel(IEvidenceRepository repository, EvidenceService evidence, IProjectRepository projects, UiErrorHandler errors, INavigationService navigation) : PageViewModel
{
    public override string Title => "Bukti";
    public override string NavKey => "evidence";

    public ObservableCollection<EvidenceItemViewModel> Items { get; } = [];
    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public IReadOnlyList<EvidenceTypeOption> TypeOptions => EvidenceTypeOption.All;

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] private EvidenceTypeOption _selectedType = EvidenceTypeOption.All[0];
    [ObservableProperty] private bool _onlyFailed;
    [ObservableProperty] private EvidenceItemViewModel? _selected;
    [ObservableProperty] private string? _verifySummary;

    public bool IsEmpty => !IsLoading && Items.Count == 0;

    protected override async Task OnLoadAsync(object? parameter)
    {
        ProjectOptions.Clear();
        ProjectOptions.Add(ProjectFilterOption.AllProjects);
        foreach (var p in await projects.ListAsync(ProjectFilter.All).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        _selectedProject = ProjectOptions.FirstOrDefault(o => o.Id == parameter as string) ?? ProjectFilterOption.AllProjects;
        OnPropertyChanged(nameof(SelectedProject));
        await QueryAsync().ConfigureAwait(true);
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value) => _ = QueryAsync();
    partial void OnSelectedTypeChanged(EvidenceTypeOption value) => _ = QueryAsync();
    partial void OnOnlyFailedChanged(bool value) => _ = QueryAsync();

    private async Task QueryAsync()
    {
        var list = await repository.ListAsync(new EvidenceQuery { ProjectId = SelectedProject?.Id, Type = SelectedType.Value, OnlyIntegrityFailed = OnlyFailed }).ConfigureAwait(true);
        Items.Clear();
        foreach (var e in list)
        {
            Items.Add(new EvidenceItemViewModel(e));
        }
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private async Task VerifyAllAsync()
    {
        var candidates = Items.Where(i => i.CanVerify).ToList();
        var failed = 0;
        var ok = await errors.RunAsync(async () =>
        {
            foreach (var item in candidates)
            {
                if (await evidence.VerifyAsync(item.Id).ConfigureAwait(true) != Domain.Findings.IntegrityStatus.Verified)
                {
                    failed++;
                }
            }
        }).ConfigureAwait(true);
        if (ok)
        {
            VerifySummary = candidates.Count == 0 ? "Tidak ada berkas bukti untuk diverifikasi."
                : failed == 0 ? $"{candidates.Count} berkas bukti diverifikasi; semua hash cocok."
                : $"{failed} dari {candidates.Count} berkas bukti gagal verifikasi hash.";
        }
        await QueryAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private Task OpenFindingAsync(EvidenceItemViewModel? item) =>
        item is null ? Task.CompletedTask : navigation.NavigateAsync<FindingDetailViewModel>(item.FindingId);
}
