using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Persistence;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Ai;
using CyberNalar.Domain.Ai;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record AiModelRowViewModel(AiModelView Model)
{
    public string Name => $"{Model.Name} · {Model.Provider}";
    public string Host => Model.EndpointHost ?? "—";
    public string LocalityText => Model.Locality == AiLocality.Local ? "Lokal" : "Jarak jauh";
    public string LocalityTone => Model.Locality == AiLocality.Local ? "success" : "warning";
}

public sealed record ConsentRowViewModel(ConsentView Consent, DateTimeOffset Now)
{
    public string Id => Consent.Id;
    public string Model => Consent.ModelName;
    public string Detail => $"Redaksi {(Consent.RedactionProfile == "strict" ? "ketat (tanpa kode)" : "standar")} · {string.Join(", ", Consent.DataCategories)}";
    public string Validity => Consent.RevokedAt is { } r ? $"Dicabut {Format(r)}"
        : Consent.ExpiresAt <= Now ? $"Kedaluwarsa {Format(Consent.ExpiresAt)}"
        : $"Berlaku sampai {Format(Consent.ExpiresAt)}";
    public bool IsActive => Consent.IsActive(Now);
    public string Tone => IsActive ? "success" : "neutral";

    private static string Format(DateTimeOffset t) => t.ToLocalTime().ToString("d MMM yyyy", CultureInfo.GetCultureInfo("id-ID"));
}

/// <summary>
/// 22 · Model AI. Penyedia bawaan Ollama lokal; penyedia jarak jauh (OpenAI-compatible, 9Router) hanya dapat dipakai
/// bila workspace tidak luring dan proyek memberi persetujuan berbatas waktu dengan profil redaksi. Kunci API hanya
/// disimpan di memori sesi aplikasi (penyimpan rahasia OS belum tersedia) dan dikirim ke engine lewat header.
/// </summary>
public sealed partial class AiModelSettingsViewModel(
    AiAnalysisService ai,
    IWorkspaceManager workspaces,
    IProjectRepository projects,
    IClock clock,
    UiErrorHandler errors) : PageViewModel
{
    public override string Title => "Model AI";
    public override string NavKey => "settings";

    public static IReadOnlyList<ChoiceOption<string>> ProviderKinds { get; } =
    [
        new(AiLocalityRule.Ollama, "Ollama (lokal)"),
        new(AiLocalityRule.OpenAiCompatible, "Server OpenAI-compatible"),
        new(AiLocalityRule.NineRouter, "9Router"),
    ];

    public static IReadOnlyList<ChoiceOption<string>> RedactionProfiles { get; } =
    [
        new("standard", "Standar: rahasia, email, path, host internal diredaksi"),
        new("strict", "Ketat: juga tanpa potongan kode"),
    ];

    public ObservableCollection<AiModelRowViewModel> Models { get; } = [];
    public ObservableCollection<ConsentRowViewModel> Consents { get; } = [];
    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public ObservableCollection<string> AvailableModels { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(NeedsCredential), nameof(LocalityText), nameof(LocalityTone), nameof(IsRemote))] private ChoiceOption<string> _selectedKind = ProviderKinds[0];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LocalityText), nameof(LocalityTone), nameof(IsRemote))] private string _baseUrl = string.Empty;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LocalityText), nameof(LocalityTone), nameof(IsRemote))] private string _model = string.Empty;
    [ObservableProperty] private string _embedModel = string.Empty;
    [ObservableProperty] private decimal? _contextLength = 8192;
    [ObservableProperty] private decimal? _timeoutSeconds = 300;
    [ObservableProperty] private bool _disableThinking = true;
    [ObservableProperty] private string _credential = string.Empty;
    [ObservableProperty] private bool _hasStoredCredential;
    [ObservableProperty] private string? _testResult;
    [ObservableProperty] private string _testTone = "neutral";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIdle))] private bool _isBusy;
    [ObservableProperty] private bool _offlineMode;
    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] private ChoiceOption<string> _selectedRedaction = RedactionProfiles[0];
    [ObservableProperty] private decimal? _consentDays = 30;

    public bool IsIdle => !IsBusy;
    public bool NoModels => Models.Count == 0;
    public bool NoConsents => Consents.Count == 0;
    public bool NeedsCredential => SelectedKind.Value != AiLocalityRule.Ollama;
    public bool IsRemote => Current().Locality == AiLocality.Remote;
    public string LocalityText => IsRemote ? "Jarak jauh: data meninggalkan perangkat" : "Lokal: data tetap di perangkat";
    public string LocalityTone => IsRemote ? "warning" : "success";
    public string CredentialNote => HasStoredCredential
        ? "Kunci untuk penyedia ini tersimpan di memori sesi. Kosongkan kolom untuk tetap memakainya."
        : "Kunci API hanya disimpan di memori selama aplikasi terbuka dan tidak pernah ditulis ke disk atau basis data.";

    protected override async Task OnLoadAsync(object? parameter)
    {
        var s = await ai.GetSettingsAsync().ConfigureAwait(true);
        _selectedKind = ProviderKinds.FirstOrDefault(k => k.Value == s.Kind) ?? ProviderKinds[0];
        _baseUrl = s.BaseUrl;
        _model = s.Model;
        _embedModel = s.EmbedModel ?? string.Empty;
        _contextLength = s.ContextLength;
        _timeoutSeconds = s.TimeoutSeconds;
        _disableThinking = s.Think == false;
        OnPropertyChanged(string.Empty);
        HasStoredCredential = await ai.HasCredentialAsync(s).ConfigureAwait(true);
        OnPropertyChanged(nameof(CredentialNote));
        _offlineMode = workspaces.Current?.OfflineMode ?? true;
        OnPropertyChanged(nameof(OfflineMode));
        ProjectOptions.Clear();
        foreach (var p in await projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        _selectedProject = ProjectOptions.FirstOrDefault(o => o.Id == parameter as string) ?? ProjectOptions.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedProject));
        await RefreshListsAsync().ConfigureAwait(true);
    }

    partial void OnSelectedKindChanged(ChoiceOption<string> value)
    {
        if (value.Value == AiLocalityRule.Ollama && !BaseUrl.StartsWith("http://127.0.0.1", StringComparison.Ordinal))
        {
            BaseUrl = AiProviderSettings.Default.BaseUrl;
        }
        _ = RefreshCredentialAsync();
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value) => _ = RefreshListsAsync();

    partial void OnOfflineModeChanged(bool value) => _ = ApplyOfflineAsync(value);

    private async Task ApplyOfflineAsync(bool value)
    {
        if (workspaces.Current is not { } ws || ws.OfflineMode == value)
        {
            return;
        }
        await errors.RunAsync(() => workspaces.UpdateAsync(ws.WithOfflineMode(value)),
            value ? "Mode luring aktif: model jarak jauh dan pembaruan dari internet dinonaktifkan." : "Mode luring dimatikan untuk workspace ini.").ConfigureAwait(true);
        _offlineMode = workspaces.Current?.OfflineMode ?? true;
        OnPropertyChanged(nameof(OfflineMode));
    }

    private AiProviderSettings Current() => new(SelectedKind.Value, BaseUrl.Trim(), Model.Trim(),
        string.IsNullOrWhiteSpace(EmbedModel) ? null : EmbedModel.Trim(), (int)(ContextLength ?? 8192),
        SelectedKind.Value == AiLocalityRule.Ollama ? (DisableThinking ? false : null) : null, (int)(TimeoutSeconds ?? 300));

    private async Task RefreshCredentialAsync()
    {
        HasStoredCredential = await ai.HasCredentialAsync(Current()).ConfigureAwait(true);
        OnPropertyChanged(nameof(CredentialNote));
    }

    private async Task RefreshListsAsync()
    {
        Models.Clear();
        foreach (var m in await ai.ListModelsAsync().ConfigureAwait(true))
        {
            Models.Add(new AiModelRowViewModel(m));
        }
        Consents.Clear();
        if (SelectedProject?.Id is { } projectId)
        {
            var now = clock.UtcNow;
            foreach (var c in await ai.ConsentsAsync(projectId).ConfigureAwait(true))
            {
                Consents.Add(new ConsentRowViewModel(c, now));
            }
        }
        OnPropertyChanged(nameof(NoModels));
        OnPropertyChanged(nameof(NoConsents));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var settings = Current();
        if (await errors.RunAsync(() => ai.SaveSettingsAsync(settings, NeedsCredential && Credential.Length > 0 ? Credential : null), "Pengaturan model disimpan.").ConfigureAwait(true))
        {
            Credential = string.Empty;
            await RefreshCredentialAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task TestAsync()
    {
        IsBusy = true;
        TestResult = "Menguji koneksi…";
        TestTone = "neutral";
        try
        {
            var settings = Current();
            AiConnectionResult? result = null;
            if (NeedsCredential && Credential.Length > 0)
            {
                await errors.RunAsync(() => ai.SaveSettingsAsync(settings, Credential)).ConfigureAwait(true);
                Credential = string.Empty;
                await RefreshCredentialAsync().ConfigureAwait(true);
            }
            if (!await errors.RunAsync(async () => result = await ai.TestConnectionAsync(settings).ConfigureAwait(true)).ConfigureAwait(true) || result is null)
            {
                TestResult = "Uji koneksi gagal.";
                TestTone = "error";
                return;
            }
            AvailableModels.Clear();
            foreach (var m in result.Models)
            {
                AvailableModels.Add(m);
            }
            TestTone = result is { Reachable: true, ModelAvailable: true } ? "success" : "warning";
            TestResult = !result.Reachable ? $"Tidak terjangkau: {result.Error}"
                : !result.ModelAvailable ? $"Terjangkau ({result.LatencyMs:0} ms), tetapi model \"{settings.Model}\" tidak tersedia. {result.Models.Count} model ditemukan."
                : $"Terjangkau ({result.LatencyMs:0} ms) · model tersedia" + (result.EmbedModelAvailable switch
                {
                    true => " · model embedding tersedia",
                    false => " · model embedding tidak ditemukan (pencarian memakai BM25 saja)",
                    _ => string.Empty,
                });
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void UseModel(string? name)
    {
        if (!string.IsNullOrEmpty(name))
        {
            Model = name;
        }
    }

    [RelayCommand]
    private async Task GrantAsync()
    {
        if (SelectedProject?.Id is not { } projectId)
        {
            return;
        }
        IReadOnlyList<string> categories = SelectedRedaction.Value == "strict"
            ? ["finding_metadata", "scanner_output", "analyst_notes", "kb_references"]
            : ["finding_metadata", "scanner_output", "code_snippet", "analyst_notes", "kb_references"];
        if (await errors.RunAsync(() => ai.GrantConsentAsync(projectId, Current(), (int)(ConsentDays ?? 30), SelectedRedaction.Value, categories),
            "Persetujuan diberikan untuk proyek ini; dapat dicabut kapan saja.").ConfigureAwait(true))
        {
            await RefreshListsAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RevokeAsync(ConsentRowViewModel? row)
    {
        if (row is null || SelectedProject?.Id is not { } projectId)
        {
            return;
        }
        if (await errors.RunAsync(() => ai.RevokeConsentAsync(projectId, row.Id), "Persetujuan dicabut.").ConfigureAwait(true))
        {
            await RefreshListsAsync().ConfigureAwait(true);
        }
    }
}
