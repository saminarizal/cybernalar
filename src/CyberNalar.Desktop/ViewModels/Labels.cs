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

    /// <summary>Label dari <see cref="ValidationPolicy.Label"/>; nada dan ikon mengikuti komponen status Figma.</summary>
    public static (string Text, string Tone, string Icon) ForValidation(ValidationStatus s) => s switch
    {
        ValidationStatus.UnderReview => (ValidationPolicy.Label(s), "info", "eye"),
        ValidationStatus.Confirmed => (ValidationPolicy.Label(s), "error", "check"),
        ValidationStatus.FalsePositive => (ValidationPolicy.Label(s), "neutral", "x"),
        ValidationStatus.Duplicate => (ValidationPolicy.Label(s), "neutral", "layers"),
        ValidationStatus.RiskAccepted => (ValidationPolicy.Label(s), "warning", "shield"),
        ValidationStatus.NeedsMoreEvidence => (ValidationPolicy.Label(s), "warning", "search"),
        ValidationStatus.NotApplicable => (ValidationPolicy.Label(s), "neutral", "x"),
        ValidationStatus.FixedVerified => (ValidationPolicy.Label(s), "success", "check-circle"),
        _ => (ValidationPolicy.Label(ValidationStatus.NotValidated), "neutral", "clock"),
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
        EvidenceType.RawResult => "Hasil alat (mentah)",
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
