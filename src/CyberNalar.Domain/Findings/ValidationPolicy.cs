namespace CyberNalar.Domain.Findings;

/// <summary>
/// Aturan status validasi manusia (ADR-0019 §6): label, panjang justifikasi minimum, transisi yang sah,
/// dan pembeda antara status yang sudah diputuskan analis dan yang masih terbuka.
/// </summary>
public static class ValidationPolicy
{
    /// <summary>Justifikasi untuk keputusan penting harus cukup panjang untuk dapat diaudit.</summary>
    public const int ImportantJustificationLength = 20;

    public const int MinimalJustificationLength = 3;

    /// <summary>Status yang dapat dipilih analis di formulir validasi, berurutan sesuai alur kerja.</summary>
    public static IReadOnlyList<ValidationStatus> Selectable { get; } =
    [
        ValidationStatus.UnderReview,
        ValidationStatus.Confirmed,
        ValidationStatus.FalsePositive,
        ValidationStatus.Duplicate,
        ValidationStatus.NeedsMoreEvidence,
        ValidationStatus.RiskAccepted,
        ValidationStatus.NotApplicable,
        ValidationStatus.FixedVerified,
    ];

    public static string Label(ValidationStatus status) => status switch
    {
        ValidationStatus.NotValidated => "Not reviewed",
        ValidationStatus.UnderReview => "Under review",
        ValidationStatus.Confirmed => "Confirmed",
        ValidationStatus.FalsePositive => "False positive",
        ValidationStatus.Duplicate => "Duplicate",
        ValidationStatus.NeedsMoreEvidence => "Needs investigation",
        ValidationStatus.RiskAccepted => "Accepted risk",
        ValidationStatus.NotApplicable => "Not applicable",
        ValidationStatus.FixedVerified => "Fix verified",
        _ => status.ToString(),
    };

    /// <summary>Perubahan ke status ini mengubah kesimpulan atas temuan, sehingga butuh justifikasi panjang.</summary>
    public static bool IsImportant(ValidationStatus status) => status is ValidationStatus.Confirmed
        or ValidationStatus.FalsePositive or ValidationStatus.Duplicate or ValidationStatus.RiskAccepted
        or ValidationStatus.NotApplicable or ValidationStatus.FixedVerified;

    public static int MinimumJustificationLength(ValidationStatus status) =>
        IsImportant(status) ? ImportantJustificationLength : MinimalJustificationLength;

    /// <summary>Sudah diputuskan analis (bukan keadaan terbuka).</summary>
    public static bool IsDecided(ValidationStatus status) =>
        status is not (ValidationStatus.NotValidated or ValidationStatus.UnderReview or ValidationStatus.NeedsMoreEvidence);

    /// <summary>Wajib merujuk bukti yang tersimpan.</summary>
    public static bool RequiresEvidence(ValidationStatus status) => status is ValidationStatus.Confirmed or ValidationStatus.FixedVerified;

    /// <summary>
    /// Transisi yang ditolak: kembali ke "not reviewed" (riwayat tidak dihapus), keputusan yang sama berulang,
    /// dan "perbaikan terverifikasi" tanpa konfirmasi sebelumnya.
    /// </summary>
    public static void EnsureTransition(ValidationStatus from, ValidationStatus to)
    {
        if (to == ValidationStatus.NotValidated)
        {
            throw new DomainRuleException("The status cannot go back to Not reviewed; record a new decision.");
        }
        if (from == to && to != ValidationStatus.UnderReview && to != ValidationStatus.NeedsMoreEvidence)
        {
            throw new DomainRuleException($"The finding already has status {Label(to)}.");
        }
        if (to == ValidationStatus.FixedVerified && from is not (ValidationStatus.Confirmed or ValidationStatus.RiskAccepted))
        {
            throw new DomainRuleException("Fix verified is only for findings previously confirmed or with accepted risk.");
        }
    }
}
