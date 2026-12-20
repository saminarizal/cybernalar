using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Label dan nada (kelas gaya) untuk status. Teks sama dengan komponen Figma.</summary>
public static class Labels
{
    public static (string Text, string Tone) ForSeverity(Severity s) => s switch
    {
        Severity.Critical => ("Kritis", "critical"),
        Severity.High => ("Tinggi", "high"),
        Severity.Medium => ("Sedang", "medium"),
        Severity.Low => ("Rendah", "low"),
        Severity.Info => ("Info", "severity-info"),
        _ => ("Tidak ada", "neutral"),
    };

    public static (string Text, string Tone, string Icon) ForValidation(ValidationStatus s) => s switch
    {
        ValidationStatus.Confirmed => ("Terkonfirmasi", "error", "check"),
        ValidationStatus.FalsePositive => ("Positif palsu", "neutral", "x"),
        ValidationStatus.RiskAccepted => ("Risiko diterima", "warning", "shield"),
        ValidationStatus.NeedsMoreEvidence => ("Butuh bukti", "info", "eye"),
        ValidationStatus.NotApplicable => ("Tidak berlaku", "neutral", "x"),
        ValidationStatus.FixedVerified => ("Perbaikan terverifikasi", "success", "check-circle"),
        _ => ("Belum divalidasi", "neutral", "clock"),
    };

    public static string ForHypothesis(HypothesisLabel? label) => label switch
    {
        HypothesisLabel.LikelyTruePositive => "Hipotesis: kemungkinan positif benar",
        HypothesisLabel.LikelyFalsePositive => "Hipotesis: kemungkinan positif palsu",
        HypothesisLabel.InsufficientEvidence => "Hipotesis: bukti tidak cukup",
        HypothesisLabel.OutOfModelScope => "Di luar cakupan model",
        _ => "Belum ada hipotesis",
    };

    public static string ForEvidence(EvidenceType t) => t switch
    {
        EvidenceType.RawResult => "SARIF mentah",
        EvidenceType.CodeSnippet => "Cuplikan kode",
        EvidenceType.HttpExchange => "Pertukaran HTTP",
        EvidenceType.Attachment => "Lampiran",
        EvidenceType.Note => "Catatan analis",
        EvidenceType.ToolLog => "Log alat",
        _ => t.ToString(),
    };

    public static (string Text, string Tone) ForIntegrity(IntegrityStatus s) => s switch
    {
        IntegrityStatus.Verified => ("Hash cocok", "success"),
        IntegrityStatus.Failed => ("Integritas gagal", "error"),
        _ => ("Belum diverifikasi", "neutral"),
    };

    public static string ForDomain(AssessmentDomain d) => d switch
    {
        AssessmentDomain.Sast => AssessmentTypeNames.Label(AssessmentType.Sast),
        AssessmentDomain.Dast => AssessmentTypeNames.Label(AssessmentType.Dast),
        AssessmentDomain.Sca => AssessmentTypeNames.Label(AssessmentType.Sca),
        AssessmentDomain.DesktopArtifact => AssessmentTypeNames.Label(AssessmentType.DesktopArtifact),
        AssessmentDomain.Configuration => AssessmentTypeNames.Label(AssessmentType.Configuration),
        _ => "Campuran",
    };

    public static string Bytes(long? bytes) => bytes switch
    {
        null => "—",
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };

    public static string ShortHash(string? sha) => sha is { Length: 64 } ? $"{sha[..4]}…{sha[^4..]}" : "—";
}
