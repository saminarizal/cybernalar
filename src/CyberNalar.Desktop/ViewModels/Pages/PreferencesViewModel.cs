using System.Collections.ObjectModel;
using System.Globalization;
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
    public string Created => Info.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"));
    public string Size => Labels.Bytes(Info.SizeBytes);
    public string Kind => Info.Encrypted ? "Terenkripsi" : "Tidak terenkripsi";
    public string KindTone => Info.Encrypted ? "success" : "warning";
}

public sealed record MigrationItemViewModel(MigrationInfo Info)
{
    public string Version => Info.Version.ToString("0000", CultureInfo.InvariantCulture);
    public string Name => Info.Name;
    public string Applied => Info.AppliedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("id-ID"));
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

    public override string Title => "Preferensi";
    public override string NavKey => "settings";

    public IReadOnlyList<ThemeOption> Themes { get; } =
    [
        new(ThemePreference.Dark, "Gelap"),
        new(ThemePreference.Light, "Terang"),
        new(ThemePreference.System, "Ikuti sistem"),
    ];

    public IReadOnlyList<DensityOption> Densities { get; } =
    [
        new(TableDensity.Comfortable, "Nyaman (baris 40 px)"),
        new(TableDensity.Compact, "Padat (baris 32 px)"),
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
    public string Retention => workspaces.Current?.RetentionDays is { } d ? $"{d} hari setelah proyek diarsipkan" : "Disimpan sampai dihapus manual";
    public string NetworkMode => workspaces.Current?.OfflineMode == false ? "Daring diizinkan" : "Luring";
    public string DatabaseSize => Labels.Bytes(Database?.SizeBytes);
    public string Integrity => Database is null ? "—" : Database.IntegrityOk ? "PRAGMA integrity_check: ok" : "PRAGMA integrity_check gagal";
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
        var dialog = new PassphraseDialogViewModel("Buat cadangan",
            "Isi frasa sandi (minimal 12 karakter) untuk mengenkripsi cadangan dengan AES-256-GCM. Kosongkan untuk cadangan tanpa enkripsi. Frasa sandi tidak disimpan; tanpa frasa sandi itu cadangan tidak dapat dipulihkan.",
            requireConfirmation: true, optional: true);
        if (!await dialogs.ShowAsync(dialog).ConfigureAwait(true))
        {
            return;
        }
        IsWorking = true;
        try
        {
            var passphrase = string.IsNullOrEmpty(dialog.Passphrase) ? null : dialog.Passphrase;
            if (await errors.RunAsync(() => maintenance.CreateBackupAsync(passphrase), "Cadangan dibuat.").ConfigureAwait(true))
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
        var path = await picker.PickFileAsync("Pilih berkas cadangan", [FilePickerService.Backup]).ConfigureAwait(true);
        if (path is not null)
        {
            await RestoreAsync(path).ConfigureAwait(true);
        }
    }

    private async Task RestoreAsync(string path)
    {
        if (!await dialogs.ConfirmAsync("Pulihkan cadangan?",
                $"Basis data workspace akan diganti dengan isi \"{Path.GetFileName(path)}\". Basis data saat ini disimpan dulu sebagai salinan pra-pemulihan di folder cadangan. Cadangan harus berasal dari workspace yang sama dan log auditnya harus utuh.",
                "Pulihkan", destructive: true).ConfigureAwait(true))
        {
            return;
        }
        string? passphrase = null;
        if (path.EndsWith(".cnbak", StringComparison.OrdinalIgnoreCase))
        {
            var dialog = new PassphraseDialogViewModel("Frasa sandi cadangan", "Cadangan ini terenkripsi. Masukkan frasa sandi yang dipakai saat membuatnya.", requireConfirmation: false, optional: false);
            if (!await dialogs.ShowAsync(dialog).ConfigureAwait(true))
            {
                return;
            }
            passphrase = dialog.Passphrase;
        }
        IsWorking = true;
        try
        {
            if (await errors.RunAsync(() => maintenance.RestoreAsync(path, passphrase), "Cadangan dipulihkan.").ConfigureAwait(true))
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
                    ? ($"Rantai hash utuh: {result.EntryCount} entri diperiksa.", "success")
                    : ($"Rantai hash putus pada entri #{result.FirstBrokenSeq}. Log audit telah diubah di luar aplikasi.", "error");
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
