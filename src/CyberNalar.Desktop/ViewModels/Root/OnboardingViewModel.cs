using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Pengenalan tiga langkah; langkah keempat adalah penyiapan workspace.</summary>
public sealed partial class OnboardingViewModel(MainWindowViewModel root) : ViewModelBase
{
    public const int TotalSteps = 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepLabel), nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(CanGoBack))]
    private int _step = 1;

    public string StepLabel => $"STEP {Step} OF {TotalSteps}";
    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool CanGoBack => Step > 1;

    public IReadOnlyList<FlowStep> Flow { get; } =
    [
        new("1", "Project and permission", "Record the asset owner, the permission document, and the permitted assessment types."),
        new("2", "Scope", "Define the paths, URLs, hosts, packages, or artifacts that may be assessed."),
        new("3", "Import tool results", "SAST, DAST, and SCA results from your tools are normalized without rescanning."),
        new("4", "Validation and reports", "You decide the status of every finding; the report is built from those decisions."),
    ];

    [RelayCommand]
    private void Next()
    {
        if (Step >= TotalSteps - 1)
        {
            root.ShowWorkspaceSetup();
            return;
        }
        Step++;
    }

    [RelayCommand]
    private void Back()
    {
        if (Step > 1)
        {
            Step--;
        }
        else
        {
            root.ShowWelcome();
        }
    }

    [RelayCommand]
    private void Skip() => root.ShowWorkspaceSetup();
}

public sealed record FlowStep(string Step, string Title, string Body);
