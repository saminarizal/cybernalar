using System.Collections.ObjectModel;
using System.Globalization;
using CyberNalar.Domain;
// Beberapa nilai awal ditulis langsung ke field agar handler perubahan (kueri ulang) tidak terpicu saat pemuatan.
#pragma warning disable MVVMTK0034
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Dialogs;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record ThemeOption(ThemePreference Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record DensityOption(TableDensity Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record BackupItemViewModel(BackupInfo Info)
{
    public string Name => Path.GetFileName(Info.Path);
    public string Created => Info.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"));
    public string Size => Labels.Bytes(Info.SizeBytes);
    public string Kind => Info.Encrypted ? "Encrypted" : "Not encrypted";
    public string KindTone => Info.Encrypted ? "success" : "warning";
}

public sealed record MigrationItemViewModel(MigrationInfo Info)
{
    public string Version => Info.Version.ToString("0000", CultureInfo.InvariantCulture);
    public string Name => Info.Name;
    public string Applied => Info.AppliedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"));
    public string Checksum => Labels.ShortHash(Info.Checksum);
}

/// <summary>Preferensi aplikasi, informasi workspace, basis data lokal, cadangan dan pemulihan, serta verifikasi log audit.</summary>
public sealed partial class PreferencesViewModel(
    ThemeService theme,
    IWorkspaceManager workspaces,
    IDatabaseMaintenance maintenance,
    DialogService dialogs,
    FilePickerService picker,
    UiErrorHandler errors,
    ShellViewModel shell,
    INavigationService navigation) : PageViewModel
{
    [RelayCommand]
    private Task OpenAiModels() => navigation.NavigateAsync<AiModelSettingsViewModel>();

    public override string Title => "Preferences";
    public override string NavKey => "settings";

    public IReadOnlyList<ThemeOption> Themes { get; } =
    [
        new(ThemePreference.Dark, "Dark"),
        new(ThemePreference.Light, "Light"),
        new(ThemePreference.System, "Follow system"),
    ];

    public IReadOnlyList<DensityOption> Densities { get; } =
    [
        new(TableDensity.Comfortable, "Comfortable (40 px rows)"),
        new(TableDensity.Compact, "Compact (32 px rows)"),
    ];

    public ObservableCollection<BackupItemViewModel> Backups { get; } = [];
    public ObservableCollection<MigrationItemViewModel> Migrations { get; } = [];

    [ObservableProperty] private ThemeOption? _selectedTheme;
    [ObservableProperty] private DensityOption? _selectedDensity;
    [ObservableProperty] private DatabaseInfo? _database;
    [ObservableProperty] private string? _auditResult;
    [ObservableProperty] private string _auditTone = "neutral";
    [ObservableProperty] private bool _isWorking;

    public string WorkspaceName => workspaces.Current?.Name ?? "—";
    public string WorkspacePath => workspaces.Current?.RootPath ?? "—";
    public string Retention => workspaces.Current?.RetentionDays is { } d ? $"{Counted.Of(d, "day")} after the project is archived" : "Kept until deleted manually";
    public string NetworkMode => workspaces.Current?.OfflineMode == false ? "Online allowed" : "Offline";
    public string DatabaseSize => Labels.Bytes(Database?.SizeBytes);
    public string Integrity => Database is null ? "—" : Database.IntegrityOk ? "PRAGMA integrity_check: ok" : "PRAGMA integrity_check failed";
    public string IntegrityTone => Database?.IntegrityOk == true ? "success" : "error";
    public bool HasBackups => Backups.Count > 0;

    public bool IsDarkTheme
    {
        get => SelectedTheme?.Value == ThemePreference.Dark;
        set => SetTheme(ThemePreference.Dark, value);
    }

    public bool IsLightTheme
    {
        get => SelectedTheme?.Value == ThemePreference.Light;
        set => SetTheme(ThemePreference.Light, value);
    }

    public bool IsSystemTheme
    {
        get => SelectedTheme?.Value == ThemePreference.System;
        set => SetTheme(ThemePreference.System, value);
    }

    private void SetTheme(ThemePreference preference, bool selected)
    {
        if (selected)
        {
            SelectedTheme = Themes.First(t => t.Value == preference);
        }
    }

    protected override async Task OnLoadAsync(object? parameter)
    {
        _selectedTheme = Themes.First(t => t.Value == theme.Current);
        _selectedDensity = Densities.First(d => d.Value == theme.Density);
        OnPropertyChanged(nameof(SelectedTheme));
        OnPropertyChanged(nameof(SelectedDensity));
        await RefreshDatabaseAsync().ConfigureAwait(true);
    }

    private async Task RefreshDatabaseAsync()
    {
        Database = await maintenance.GetInfoAsync().ConfigureAwait(true);
        Migrations.Clear();
        foreach (var m in Database.Migrations)
        {
            Migrations.Add(new MigrationItemViewModel(m));
        }
        Backups.Clear();
        foreach (var b in await maintenance.ListBackupsAsync().ConfigureAwait(true))
        {
            Backups.Add(new BackupItemViewModel(b));
        }
        OnPropertyChanged(string.Empty);
    }

    partial void OnSelectedThemeChanged(ThemeOption? value)
    {
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(IsSystemTheme));
        if (value is not null && value.Value != theme.Current)
        {
            _ = theme.SetAsync(value.Value);
        }
    }

    partial void OnSelectedDensityChanged(DensityOption? value)
    {
        if (value is not null && value.Value != theme.Density)
        {
            _ = theme.SetDensityAsync(value.Value);
        }
    }

    [RelayCommand]
    private async Task CreateBackupAsync()
    {
        var dialog = new PassphraseDialogViewModel("Create backup",
            "Enter a passphrase (at least 12 characters) to encrypt the backup with AES-256-GCM. Leave empty for an unencrypted backup. The passphrase is not stored; without it the backup cannot be restored.",
            requireConfirmation: true, optional: true);
        if (!await dialogs.ShowAsync(dialog).ConfigureAwait(true))
        {
            return;
        }
        IsWorking = true;
        try
        {
            var passphrase = string.IsNullOrEmpty(dialog.Passphrase) ? null : dialog.Passphrase;
            if (await errors.RunAsync(() => maintenance.CreateBackupAsync(passphrase), "Backup created.").ConfigureAwait(true))
            {
                await RefreshDatabaseAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task RestoreFromListAsync(BackupItemViewModel? item)
    {
        if (item is not null)
        {
            await RestoreAsync(item.Info.Path).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RestoreFromFileAsync()
    {
        var path = await picker.PickFileAsync("Choose backup file", [FilePickerService.Backup]).ConfigureAwait(true);
        if (path is not null)
        {
            await RestoreAsync(path).ConfigureAwait(true);
        }
    }

    private async Task RestoreAsync(string path)
    {
        if (!await dialogs.ConfirmAsync("Restore backup?",
                $"The workspace database will be replaced with the contents of \"{Path.GetFileName(path)}\". The current database is first saved as a pre-restore copy in the backup folder. The backup must come from the same workspace and its audit log must be intact.",
                "Restore", destructive: true).ConfigureAwait(true))
        {
            return;
        }
        string? passphrase = null;
        if (path.EndsWith(".cnbak", StringComparison.OrdinalIgnoreCase))
        {
            var dialog = new PassphraseDialogViewModel("Backup passphrase", "This backup is encrypted. Enter the passphrase used to create it.", requireConfirmation: false, optional: false);
            if (!await dialogs.ShowAsync(dialog).ConfigureAwait(true))
            {
                return;
            }
            passphrase = dialog.Passphrase;
        }
        IsWorking = true;
        try
        {
            if (await errors.RunAsync(() => maintenance.RestoreAsync(path, passphrase), "Backup restored.").ConfigureAwait(true))
            {
                await shell.RefreshAfterRestoreAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task VerifyAuditAsync()
    {
        IsWorking = true;
        try
        {
            await errors.RunAsync(async () =>
            {
                var result = await maintenance.VerifyAuditChainAsync().ConfigureAwait(true);
                (AuditResult, AuditTone) = result.IsIntact
                    ? ($"Hash chain intact: {Counted.Of(result.EntryCount, "entry", "entries")} checked.", "success")
                    : ($"The hash chain breaks at entry #{result.FirstBrokenSeq}. The audit log was modified outside the app.", "error");
            }).ConfigureAwait(true);
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private Task<bool> RefreshAsync() => errors.RunAsync(RefreshDatabaseAsync);
}
