using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Domain.Assessments;

namespace CyberNalar.Desktop.ViewModels.Pages;

/// <summary>Pilihan jenis asesmen dengan checkbox.</summary>
public sealed partial class AssessmentTypeOption(AssessmentType type, bool isSelected) : ViewModelBase
{
    [ObservableProperty]
    private bool _isSelected = isSelected;

    public AssessmentType Type { get; } = type;

    public string Label { get; } = AssessmentTypeNames.Label(type);

    public static List<AssessmentTypeOption> All(params AssessmentType[] selected) =>
        Enum.GetValues<AssessmentType>().Select(t => new AssessmentTypeOption(t, selected.Contains(t))).ToList();
}
