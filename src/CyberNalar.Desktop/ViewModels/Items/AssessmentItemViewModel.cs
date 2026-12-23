using System.Globalization;
using CyberNalar.Application.Imports;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain;
using CyberNalar.Domain.Assessments;

namespace CyberNalar.Desktop.ViewModels;

public sealed record AssessmentItemViewModel(AssessmentSummary Summary)
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public string AssessmentId => Summary.Assessment.Id;
    public string Name => Summary.Assessment.Name;
    public string ProjectId => Summary.Assessment.ProjectId;
    public string ProjectName => Summary.ProjectName;
    public string Domain => Labels.ForDomain(Summary.Assessment.Domain);
    public string Kind => Summary.Assessment.IsVerification ? "Verify again" : "Assessment";
    public string Created => Summary.Assessment.CreatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", English);
    public string LastImport => Summary.LastImportAt?.ToLocalTime().ToString("d MMM yyyy HH:mm", English) ?? "No imports yet";
    public string Counts => $"{Counted.Of(Summary.SourceCount, "source")} · {Counted.Of(Summary.FindingCount, "finding")}";
    public (string Text, string Tone) Status => Summary.Assessment.Status switch
    {
        AssessmentStatus.Draft => ("Draft", "neutral"),
        AssessmentStatus.Importing => ("Importing", "info"),
        AssessmentStatus.Ready => ("Ready for review", "success"),
        _ => ("Archived", "neutral"),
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
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public string FileName => Source.OriginalFilename;
    public string Tool => string.Join(" ", new[] { Source.ToolName, Source.ToolVersion }.Where(x => !string.IsNullOrEmpty(x))) is { Length: > 0 } t ? t : "Tool not recognized";
    public string Format => Source.DetectedFormat == "unknown" ? "Format not detected yet" : $"{ViewModels.Imports.ImportFileViewModel.FormatLabel(Source.DetectedFormat)} · Level {Source.SupportLevel ?? "—"}";
    public string When => Source.ImportedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", English) + (Source.AssetName is { } a ? $" · asset {a}" : string.Empty);
    public string Counts => Source.Status == "completed"
        ? $"{Counted.Of(Source.RawCount, "result")} · {Source.NewFindingCount} new findings · {Source.MergedFindingCount} merged · {Source.QuarantinedCount} out of scope"
        : Source.FailureReason ?? string.Empty;
    public string Hash => $"sha256 {Labels.ShortHash(Source.Sha256)} · engine {Source.EngineVersion}" + (Source.ParserVersion is { } pv ? $" · {pv}" : string.Empty);
    public (string Text, string Tone) State => Source.Withdrawn ? ("Withdrawn", "neutral") : Source.Status switch
    {
        "completed" => ("Done", "success"),
        "failed" => ("Failed", "error"),
        "cancelled" => ("Cancelled", "neutral"),
        _ => (ViewModels.Imports.ImportFileViewModel.StageLabel(Source.Status), "info"),
    };
    public string StateText => State.Text;
    public string StateTone => State.Tone;
    public int WarningCount => Source.Warnings.Count;
    public bool HasWarnings => Source.Warnings.Count > 0;
    public string WarningsText => string.Join("\n", Source.Warnings);
}
