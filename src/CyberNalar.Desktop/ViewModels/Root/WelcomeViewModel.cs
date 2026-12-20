using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels;

public sealed partial class WelcomeViewModel(MainWindowViewModel root, WorkspaceSetupService workspaces, IAppPreferencesStore preferences, FilePickerService picker, UiErrorHandler errors) : ViewModelBase
{
    public IReadOnlyList<IconText> Points { get; } =
    [
        new("shield", "Hanya hasil dari asesmen yang Anda punya izin"),
        new("sparkle", "Hipotesis AI selalu disertai faktor penjelas (SHAP/LIME)"),
        new("lock", "Luring secara default; data tidak keluar tanpa persetujuan"),
    ];

    public IReadOnlyList<string> Boundaries { get; } =
    [
        "Tidak memindai atau menyerang target apa pun",
        "Tidak mengirim kode atau temuan ke cloud tanpa persetujuan per proyek",
        "Tidak menjadikan hipotesis AI sebagai keputusan validasi",
        "Tidak menyimpan kunci API sebagai teks biasa",
    ];

    [RelayCommand]
    private void CreateWorkspace()
    {
        if (preferences.Current.OnboardingCompleted)
        {
            root.ShowWorkspaceSetup();
        }
        else
        {
            root.ShowOnboarding();
        }
    }

    [RelayCommand]
    private async Task OpenWorkspaceAsync()
    {
        var folder = await picker.PickFolderAsync("Pilih folder workspace CyberNalar").ConfigureAwait(true);
        if (folder is null)
        {
            return;
        }
        if (await errors.RunAsync(() => workspaces.OpenAsync(folder)).ConfigureAwait(true))
        {
            await root.ShowShellAsync().ConfigureAwait(true);
        }
    }
}

public sealed record IconText(string Icon, string Text);
