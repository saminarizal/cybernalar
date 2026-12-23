using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;

namespace CyberNalar.Desktop.ViewModels;

public sealed partial class WelcomeViewModel(MainWindowViewModel root, WorkspaceSetupService workspaces, IAppPreferencesStore preferences, FilePickerService picker, UiErrorHandler errors) : ViewModelBase
{
    public IReadOnlyList<IconText> Points { get; } =
    [
        new("shield", "Only results from assessments you are authorized for"),
        new("sparkle", "AI hypotheses always come with explanatory factors (SHAP/LIME)"),
        new("lock", "Offline by default; data does not leave without consent"),
    ];

    public IReadOnlyList<string> Boundaries { get; } =
    [
        "Does not scan or attack any target",
        "Does not send code or findings to the cloud without per-project consent",
        "Does not turn AI hypotheses into validation decisions",
        "Does not store API keys as plain text",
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
        var folder = await picker.PickFolderAsync("Choose a CyberNalar workspace folder").ConfigureAwait(true);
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
