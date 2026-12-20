using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Domain.Findings;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record MetricViewModel(string Label, string Value, string Note);

public sealed record BarViewModel(string Label, int Value, string Tone, double Fraction)
{
    public string ValueText => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public double BarWidth => Math.Max(4, Fraction * 220);
}

/// <summary>Ikhtisar workspace dari data nyata. Tanpa data, menampilkan langkah berikutnya, bukan angka contoh.</summary>
public sealed partial class DashboardViewModel(IDashboardQueries dashboard, IWorkspaceManager workspaces, IClock clock, INavigationService navigation) : PageViewModel
{
    public override string Title => "Ikhtisar";
    public override string NavKey => "dashboard";

    public string Subtitle => workspaces.Current is { } w ? $"Workspace {w.Name} · semua angka dari basis data lokal" : string.Empty;

    public ObservableCollection<MetricViewModel> Metrics { get; } = [];
    public ObservableCollection<BarViewModel> SeverityBars { get; } = [];
    public ObservableCollection<BarViewModel> ValidationBars { get; } = [];

    [ObservableProperty]
    private bool _hasProjects;

    [ObservableProperty]
    private bool _hasFindings;

    [ObservableProperty]
    private string? _authorizationWarning;

    protected override async Task OnLoadAsync(object? parameter)
    {
        var snapshot = await dashboard.GetAsync(null, clock.Today).ConfigureAwait(true);
        HasProjects = snapshot.ActiveProjects > 0;
        HasFindings = snapshot.FindingCount > 0;
        var notValidated = snapshot.ByValidation.GetValueOrDefault(ValidationStatus.NotValidated);
        var confirmed = snapshot.ByValidation.GetValueOrDefault(ValidationStatus.Confirmed);
        Metrics.Clear();
        Metrics.Add(new("Proyek aktif", Format(snapshot.ActiveProjects), "penugasan berizin"));
        Metrics.Add(new("Asesmen", Format(snapshot.AssessmentCount), "di semua proyek"));
        Metrics.Add(new("Temuan", Format(snapshot.FindingCount), "dari hasil yang diimpor"));
        Metrics.Add(new("Belum divalidasi", Format(notValidated), confirmed > 0 ? $"{Format(confirmed)} terkonfirmasi" : "menunggu tinjauan"));

        SeverityBars.Clear();
        var sevMax = Math.Max(1, snapshot.BySeverity.Values.DefaultIfEmpty(0).Max());
        foreach (var s in new[] { Severity.Critical, Severity.High, Severity.Medium, Severity.Low, Severity.Info })
        {
            var count = snapshot.BySeverity.GetValueOrDefault(s);
            var (text, tone) = Labels.ForSeverity(s);
            SeverityBars.Add(new BarViewModel(text, count, tone, (double)count / sevMax));
        }
        ValidationBars.Clear();
        var valMax = Math.Max(1, snapshot.ByValidation.Values.DefaultIfEmpty(0).Max());
        foreach (var (status, count) in snapshot.ByValidation.OrderByDescending(kv => kv.Value))
        {
            var (text, tone, _) = Labels.ForValidation(status);
            ValidationBars.Add(new BarViewModel(text, count, tone, (double)count / valMax));
        }
        AuthorizationWarning = snapshot.ExpiringAuthorizations.Count switch
        {
            0 => null,
            1 => $"Otorisasi {snapshot.ExpiringAuthorizations[0].ProjectName} berakhir dalam {snapshot.ExpiringAuthorizations[0].DaysRemaining} hari. Impor ditolak setelah {snapshot.ExpiringAuthorizations[0].ValidUntil:d MMM yyyy}.",
            var n => $"{n} otorisasi proyek berakhir dalam 14 hari. Perbarui di halaman proyek masing-masing.",
        };
        OnPropertyChanged(nameof(Subtitle));
    }

    [RelayCommand]
    private Task NewProjectAsync() => navigation.NavigateAsync<ProjectEditorViewModel>();

    [RelayCommand]
    private Task OpenProjectsAsync() => navigation.NavigateAsync<ProjectListViewModel>();

    private static string Format(int n) => n.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("id-ID"));
}
