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

    public string StepLabel => $"LANGKAH {Step} DARI {TotalSteps}";
    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool CanGoBack => Step > 1;

    public IReadOnlyList<FlowStep> Flow { get; } =
    [
        new("1", "Proyek dan izin", "Catat pemilik aset, dokumen izin, dan jenis asesmen yang diizinkan."),
        new("2", "Cakupan", "Tentukan path, URL, host, paket, atau artefak yang boleh diases."),
        new("3", "Impor hasil alat", "Hasil SAST, DAST, dan SCA dari alat Anda dinormalisasi tanpa memindai ulang."),
        new("4", "Validasi dan laporan", "Anda memutuskan status setiap temuan; laporan dibuat dari keputusan itu."),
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
