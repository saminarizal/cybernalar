using System.Globalization;
using CyberNalar.Application.Imports;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain.Assessments;

namespace CyberNalar.Desktop.ViewModels;

public sealed record AssessmentItemViewModel(AssessmentSummary Summary)
{
    private static readonly CultureInfo Indonesian = CultureInfo.GetCultureInfo("id-ID");

    public string AssessmentId => Summary.Assessment.Id;
    public string Name => Summary.Assessment.Name;
    public string ProjectId => Summary.Assessment.ProjectId;
    public string ProjectName => Summary.ProjectName;
    public string Domain => Labels.ForDomain(Summary.Assessment.Domain);
    public string Kind => Summary.Assessment.IsVerification ? "Verifikasi ulang" : "Asesmen";
    public string Created => Summary.Assessment.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", Indonesian);
    public string LastImport => Summary.LastImportAt?.ToLocalTime().ToString("d MMM yyyy HH:mm", Indonesian) ?? "Belum ada impor";
    public string Counts => $"{Summary.SourceCount} sumber · {Summary.FindingCount} temuan";
    public (string Text, string Tone) Status => Summary.Assessment.Status switch
    {
        AssessmentStatus.Draft => ("Draf", "neutral"),
        AssessmentStatus.Importing => ("Mengimpor", "info"),
        AssessmentStatus.Ready => ("Siap ditinjau", "success"),
        _ => ("Diarsipkan", "neutral"),
    };
    public string StatusText => Status.Text;
    public string StatusTone => Status.Tone;

    /// <summary>Riwayat impor asesmen ini (terbaru lebih dulu).</summary>
    public IReadOnlyList<ImportSourceItemViewModel> Imports { get; init; } = [];
    public bool HasImports => Imports.Count > 0;
    public bool CanImport => Summary.Assessment.Status != AssessmentStatus.Archived;
}

/// <summary>Satu berkas impor di riwayat asesmen: alat, format, status, dan ringkasan hasil.</summary>
public sealed record ImportSourceItemViewModel(ImportSourceSummary Source)
{
    private static readonly CultureInfo Indonesian = CultureInfo.GetCultureInfo("id-ID");

    public string FileName => Source.OriginalFilename;
    public string Tool => string.Join(" ", new[] { Source.ToolName, Source.ToolVersion }.Where(x => !string.IsNullOrEmpty(x))) is { Length: > 0 } t ? t : "Alat belum dikenali";
    public string Format => Source.DetectedFormat == "unknown" ? "Format belum dideteksi" : $"{ViewModels.Imports.ImportFileViewModel.FormatLabel(Source.DetectedFormat)} · Level {Source.SupportLevel ?? "—"}";
    public string When => Source.ImportedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", Indonesian) + (Source.AssetName is { } a ? $" · aset {a}" : string.Empty);
    public string Counts => Source.Status == "completed"
        ? $"{Source.RawCount} hasil · {Source.NewFindingCount} temuan baru · {Source.MergedFindingCount} digabung · {Source.QuarantinedCount} di luar cakupan"
        : Source.FailureReason ?? string.Empty;
    public string Hash => $"sha256 {Labels.ShortHash(Source.Sha256)} · engine {Source.EngineVersion}" + (Source.ParserVersion is { } pv ? $" · {pv}" : string.Empty);
    public (string Text, string Tone) State => Source.Withdrawn ? ("Ditarik", "neutral") : Source.Status switch
    {
        "completed" => ("Selesai", "success"),
        "failed" => ("Gagal", "error"),
        "cancelled" => ("Dibatalkan", "neutral"),
        _ => (ViewModels.Imports.ImportFileViewModel.StageLabel(Source.Status), "info"),
    };
    public string StateText => State.Text;
    public string StateTone => State.Tone;
    public int WarningCount => Source.Warnings.Count;
    public bool HasWarnings => Source.Warnings.Count > 0;
    public string WarningsText => string.Join("\n", Source.Warnings);
}
