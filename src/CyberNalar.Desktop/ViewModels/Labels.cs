using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Desktop.ViewModels;

/// <summary>Label dan nada (kelas gaya) untuk status. Teks sama dengan komponen Figma.</summary>
public static class Labels
{
    public static (string Text, string Tone) ForSeverity(Severity s) => s switch
    {
        Severity.Critical => ("Critical", "critical"),
        Severity.High => ("High", "high"),
        Severity.Medium => ("Medium", "medium"),
        Severity.Low => ("Low", "low"),
        Severity.Info => ("Info", "severity-info"),
        _ => ("None", "neutral"),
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
        HypothesisLabel.LikelyTruePositive => "Hypothesis: likely true positive",
        HypothesisLabel.LikelyFalsePositive => "Hypothesis: likely false positive",
        HypothesisLabel.InsufficientEvidence => "Hypothesis: insufficient evidence",
        HypothesisLabel.OutOfModelScope => "Outside model coverage",
        _ => "No hypothesis yet",
    };

    public static string ForEvidence(EvidenceType t) => t switch
    {
        EvidenceType.RawResult => "Tool result (raw)",
        EvidenceType.CodeSnippet => "Code snippet",
        EvidenceType.HttpExchange => "HTTP exchange",
        EvidenceType.Attachment => "Attachment",
        EvidenceType.Note => "Analyst notes",
        EvidenceType.ToolLog => "Tool log",
        _ => t.ToString(),
    };

    public static (string Text, string Tone) ForIntegrity(IntegrityStatus s) => s switch
    {
        IntegrityStatus.Verified => ("Hash matches", "success"),
        IntegrityStatus.Failed => ("Integrity failed", "error"),
        _ => ("Not verified", "neutral"),
    };

    public static string ForDomain(AssessmentDomain d) => d switch
    {
        AssessmentDomain.Sast => AssessmentTypeNames.Label(AssessmentType.Sast),
        AssessmentDomain.Dast => AssessmentTypeNames.Label(AssessmentType.Dast),
        AssessmentDomain.Sca => AssessmentTypeNames.Label(AssessmentType.Sca),
        AssessmentDomain.DesktopArtifact => AssessmentTypeNames.Label(AssessmentType.DesktopArtifact),
        AssessmentDomain.Configuration => AssessmentTypeNames.Label(AssessmentType.Configuration),
        _ => "Mixed",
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
