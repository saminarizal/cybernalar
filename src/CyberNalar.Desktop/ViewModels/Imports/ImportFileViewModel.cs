using System.Globalization;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Imports;

namespace CyberNalar.Desktop.ViewModels.Imports;

public enum ImportFileState
{
    Ready,
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled,
}

/// <summary>Satu berkas laporan di layar impor (Figma 10) dan status pemrosesannya (Figma 11).</summary>
public sealed partial class ImportFileViewModel : ViewModelBase
{
    private static readonly CultureInfo Indonesian = CultureInfo.GetCultureInfo("id-ID");

    private ImportFileViewModel(string path, string sha256, long size)
    {
        Path = path;
        Sha256 = sha256;
        SizeBytes = size;
    }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Sha256 { get; }
    public long SizeBytes { get; }
    public string Fingerprint => $"sha256 {Labels.ShortHash(Sha256)} · {FormatSize(SizeBytes)}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusTone), nameof(StatusIcon), nameof(IsBusy))]
    private ImportFileState _state = ImportFileState.Ready;

    [ObservableProperty] private string? _stage;
    [ObservableProperty] private string? _formatText;
    [ObservableProperty] private string? _levelText;
    [ObservableProperty] private string? _detail;
    [ObservableProperty] private ImportOutcome? _outcome;

    public bool IsBusy => State == ImportFileState.Running;
    public bool HasFormat => FormatText is not null;

    partial void OnFormatTextChanged(string? value) => OnPropertyChanged(nameof(HasFormat));

    partial void OnStageChanged(string? value) => OnPropertyChanged(nameof(StatusText));

    public string StatusText => State switch
    {
        ImportFileState.Ready => "Siap",
        ImportFileState.Queued => "Antre",
        ImportFileState.Running => StageLabel(Stage),
        ImportFileState.Completed => "Selesai",
        ImportFileState.Failed => "Gagal",
        _ => "Dibatalkan",
    };

    public string StatusTone => State switch
    {
        ImportFileState.Ready => "success",
        ImportFileState.Running => "info",
        ImportFileState.Completed => "success",
        ImportFileState.Failed => "error",
        _ => "neutral",
    };

    public string StatusIcon => State switch
    {
        ImportFileState.Ready or ImportFileState.Completed => "check",
        ImportFileState.Running => "loader",
        ImportFileState.Queued => "clock",
        _ => "x",
    };

    public static string StageLabel(string? stage) => stage switch
    {
        "copying" => "Menyalin",
        "queued" => "Antre di engine",
        "reading" => "Membaca",
        "validating" => "Validasi skema",
        "normalizing" => "Normalisasi",
        "correlating" => "Korelasi",
        "saving" => "Menyimpan",
        _ => "Memproses",
    };

    public static string FormatLabel(string format) => format switch
    {
        "sarif-2.1.0" => "SARIF 2.1.0",
        "semgrep-json" => "Semgrep JSON",
        "bandit-json" => "Bandit JSON",
        "trivy-json" => "Trivy JSON",
        "osv-json" => "OSV JSON",
        "zap-json" => "ZAP JSON",
        _ => "Tidak dikenal",
    };

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => (bytes / 1024d / 1024d).ToString("0.#", Indonesian) + " MB",
        >= 1024 => (bytes / 1024d).ToString("0", Indonesian) + " KB",
        _ => bytes.ToString(Indonesian) + " B",
    };

    /// <summary>Menghitung SHA-256 di mesin ini sebelum impor, agar analis dapat mencocokkannya dengan berkas asal.</summary>
    public static async Task<ImportFileViewModel> FromFileAsync(string path, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return new ImportFileViewModel(info.FullName, Convert.ToHexStringLower(hash), info.Length);
    }
}

/// <summary>Satu baris log impor (hanya-baca).</summary>
public sealed record ImportLogLine(DateTimeOffset At, string Level, string Message)
{
    public string Time => At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    public bool IsWarning => Level == "WARN";
    public bool IsError => Level == "ERROR";
}

/// <summary>Satu langkah pada stepper tahap impor (Figma 11).</summary>
public sealed partial class ImportStepViewModel(int number, string key, string label) : ViewModelBase
{
    public int Number { get; } = number;
    public string Key { get; } = key;
    public string Label { get; } = label;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone), nameof(IsActive), nameof(IsPending))]
    private int _state; // 0 menunggu, 1 aktif, 2 selesai

    [ObservableProperty] private string _caption = "—";

    public bool IsDone => State == 2;
    public bool IsActive => State == 1;
    public bool IsPending => State == 0;
    public bool HasConnector => Number > 1;
}
