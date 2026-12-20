namespace CyberNalar.Application.Abstractions;

/// <summary>Sumber waktu yang dapat diganti di pengujian.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>Tanggal kalender lokal pengguna (untuk masa berlaku otorisasi).</summary>
    DateOnly Today { get; }
}

public enum ThemePreference
{
    Dark,
    Light,
    System,
}

public enum TableDensity
{
    Comfortable,
    Compact,
}

/// <summary>Preferensi tingkat perangkat (bukan workspace): tema, workspace terakhir, status pengenalan.</summary>
public sealed record AppPreferences
{
    public ThemePreference Theme { get; init; } = ThemePreference.Dark;
    public TableDensity Density { get; init; } = TableDensity.Comfortable;
    public string? LastWorkspacePath { get; init; }
    public bool OnboardingCompleted { get; init; }
}

public interface IAppPreferencesStore
{
    AppPreferences Current { get; }

    event EventHandler<AppPreferences>? Changed;

    Task SaveAsync(AppPreferences preferences, CancellationToken cancellationToken = default);
}

/// <summary>Salinan berkas beralamat hash di workspace (dokumen izin, lampiran bukti).</summary>
public sealed record StoredFile(string RelativePath, string Sha256, long SizeBytes, string OriginalName);

public interface IContentStore
{
    /// <summary>Menyalin berkas ke workspace sebagai berkas baca-saja bernama SHA-256 isinya.</summary>
    Task<StoredFile> ImportAsync(string sourcePath, string category, CancellationToken cancellationToken = default);

    /// <summary>Menghitung ulang SHA-256 berkas tersimpan.</summary>
    Task<string?> ComputeHashAsync(string relativePath, CancellationToken cancellationToken = default);
}

/// <summary>Pemberitahuan bahwa data workspace berubah, agar halaman lain memuat ulang.</summary>
public interface IDataChangeNotifier
{
    event EventHandler<DataChange>? Changed;

    void Publish(DataChange change);
}

public sealed record DataChange(string EntityType, string? ProjectId);

public sealed class NotFoundException : Exception
{
    public NotFoundException()
    {
    }

    public NotFoundException(string message)
        : base(message)
    {
    }

    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
