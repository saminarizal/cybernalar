using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Pages;

namespace CyberNalar.Desktop.ViewModels.Dialogs;

/// <summary>Dialog otorisasi baru (perpanjangan atau perluasan izin).</summary>
public sealed partial class AuthorizationDialogViewModel(ProjectService projects, FilePickerService picker, string projectId, DateOnly today) : DialogViewModel
{
    public override string Title => "Record authorization";

    public List<AssessmentTypeOption> Types { get; } = AssessmentTypeOption.All();

    [ObservableProperty] private string _grantor = string.Empty;
    [ObservableProperty] private DateTime? _validFrom = today.ToDateTime(TimeOnly.MinValue);
    [ObservableProperty] private DateTime? _validUntil = today.AddDays(30).ToDateTime(TimeOnly.MinValue);
    [ObservableProperty] private string? _documentPath;

    public string DocumentLabel => DocumentPath is null ? "No documents yet (optional)" : Path.GetFileName(DocumentPath);

    partial void OnDocumentPathChanged(string? value) => OnPropertyChanged(nameof(DocumentLabel));

    [RelayCommand]
    private async Task AttachAsync() => DocumentPath = await picker.PickFileAsync("Choose permission document", [FilePickerService.Pdf, FilePickerService.Any]).ConfigureAwait(true) ?? DocumentPath;

    protected override async Task<bool> OnConfirmAsync()
    {
        if (ValidFrom is null || ValidUntil is null)
        {
            Error = "Enter the permission start and end dates.";
            return false;
        }
        await projects.AddAuthorizationAsync(new AddAuthorizationCommand(projectId, Grantor, DateOnly.FromDateTime(ValidFrom.Value), DateOnly.FromDateTime(ValidUntil.Value),
            Types.Where(t => t.IsSelected).Select(t => t.Type).ToList(), DocumentPath)).ConfigureAwait(true);
        return true;
    }
}
