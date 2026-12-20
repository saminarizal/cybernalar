using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Akar jendela: splash, sambutan, pengenalan, penyiapan workspace, atau shell aplikasi.</summary>
public sealed partial class MainWindowViewModel(IServiceProvider services) : ViewModelBase
{
    [ObservableProperty]
    private ViewModelBase? _content;

    public DialogService Dialogs => services.GetRequiredService<DialogService>();

    public NotificationService Notifications => services.GetRequiredService<NotificationService>();

    public async Task StartAsync()
    {
        var splash = services.GetRequiredService<SplashViewModel>();
        Content = splash;
        await splash.RunAsync().ConfigureAwait(true);
    }

    public void ShowWelcome() => Content = services.GetRequiredService<WelcomeViewModel>();

    public void ShowOnboarding() => Content = services.GetRequiredService<OnboardingViewModel>();

    public void ShowWorkspaceSetup() => Content = services.GetRequiredService<WorkspaceSetupViewModel>();

    public async Task ShowShellAsync()
    {
        var shell = services.GetRequiredService<ShellViewModel>();
        Content = shell;
        await shell.ActivateAsync().ConfigureAwait(true);
    }

    /// <summary>Dipanggil setelah workspace ditutup atau dipulihkan dari luar shell.</summary>
    public void ReturnToWelcome()
    {
        services.GetRequiredService<NavigationService>().Reset();
        ShowWelcome();
    }
}
