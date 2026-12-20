using System.Globalization;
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
}
