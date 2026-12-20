using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Infrastructure.Paths;

namespace CyberNalar.Desktop.ViewModels;

public sealed record RetentionOption(string Label, int? Days)
{
    public override string ToString() => Label;
}

/// <summary>Langkah 4: membuat workspace lokal. Validasi tampil per field sebelum menyimpan.</summary>
public sealed partial class WorkspaceSetupViewModel : ViewModelBase
{
    private readonly MainWindowViewModel _root;
    private readonly WorkspaceSetupService _workspaces;
    private readonly FilePickerService _picker;
    private readonly UiErrorHandler _errors;

    public WorkspaceSetupViewModel(MainWindowViewModel root, WorkspaceSetupService workspaces, FilePickerService picker, UiErrorHandler errors, AppPaths paths)
    {
        _root = root;
        _workspaces = workspaces;
        _picker = picker;
        _errors = errors;
        _location = Path.Combine(paths.DefaultWorkspacesDirectory, "workspace-utama");
        _retention = RetentionOptions[3];
    }

    public IReadOnlyList<RetentionOption> RetentionOptions { get; } =
    [
        new("Disimpan 30 hari setelah diarsipkan", 30),
        new("Disimpan 90 hari setelah diarsipkan", 90),
        new("Disimpan 180 hari setelah diarsipkan", 180),
        new("Disimpan 365 hari setelah diarsipkan", 365),
        new("Disimpan sampai dihapus manual", null),
    ];

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _location;

    [ObservableProperty]
    private bool _offlineMode = true;

    [ObservableProperty]
    private RetentionOption _retention;

    [ObservableProperty]
    private bool _confirmed;

    [ObservableProperty]
    private string? _nameError;

    [ObservableProperty]
    private string? _locationError;

    [ObservableProperty]
    private string? _confirmError;

    [ObservableProperty]
    private bool _isBusy;

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var folder = await _picker.PickFolderAsync("Pilih folder induk workspace").ConfigureAwait(true);
        if (folder is not null)
        {
            Location = Path.Combine(folder, string.IsNullOrWhiteSpace(Name) ? "workspace-cybernalar" : Slug(Name));
        }
    }

    [RelayCommand]
    private void Back() => _root.ShowOnboarding();

    [RelayCommand]
    private async Task CreateAsync()
    {
        NameError = string.IsNullOrWhiteSpace(Name) ? "Nama workspace wajib diisi." : null;
        LocationError = string.IsNullOrWhiteSpace(Location) || !Path.IsPathFullyQualified(Location) ? "Lokasi harus path folder lengkap." : null;
        ConfirmError = Confirmed ? null : "Centang pernyataan ini untuk melanjutkan.";
        if (NameError is not null || LocationError is not null || ConfirmError is not null)
        {
            return;
        }
        IsBusy = true;
        try
        {
            var ok = await _errors.RunAsync(() => _workspaces.CreateAsync(new CreateWorkspaceCommand(Name, Location, OfflineMode, Retention.Days, Confirmed))).ConfigureAwait(true);
            if (ok)
            {
                await _root.ShowShellAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Slug(string name) =>
        new string(name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
}
