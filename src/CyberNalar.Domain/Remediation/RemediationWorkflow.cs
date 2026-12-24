using CyberNalar.Domain.Findings;

namespace CyberNalar.Domain.Remediation;

public enum RemediationStatus
{
    Open,
    InProgress,
    PendingVerification,
    Resolved,
    Reopened,
    AcceptedRisk,
}

/// <summary>Prioritas kerja yang ditetapkan analis; terpisah dari severity alat dan dari peringkat kontekstual.</summary>
public enum RemediationPriority
{
    Critical,
    High,
    Medium,
    Low,
}

public enum VerificationOutcome
{
    Approved,
    Rejected,
}

/// <summary>
/// Aturan alur kerja remediasi (ADR-0024). Status Resolved hanya dapat dicapai lewat verifikasi berbukti yang
/// disetujui manusia; tidak ada transisi langsung. Risiko diterima dan pembukaan kembali wajib beralasan panjang.
/// </summary>
public static class RemediationWorkflow
{
    public const int MinimalReasonLength = 3;
    public const int ImportantReasonLength = 20;
    public const int MaxTitleLength = 200;

    /// <summary>Kode basis data <c>remediation_tasks.status</c> (snake_case, migrasi 0004) ke status domain.</summary>
    public static RemediationStatus? FromCode(string? code) => code switch
    {
        "open" => RemediationStatus.Open,
        "in_progress" => RemediationStatus.InProgress,
        "pending_verification" => RemediationStatus.PendingVerification,
        "resolved" => RemediationStatus.Resolved,
        "reopened" => RemediationStatus.Reopened,
        "accepted_risk" => RemediationStatus.AcceptedRisk,
        _ => null,
    };

    public static string Label(RemediationStatus status) => status switch
    {
        RemediationStatus.Open => "Open",
        RemediationStatus.InProgress => "In progress",
        RemediationStatus.PendingVerification => "Pending verification",
        RemediationStatus.Resolved => "Resolved",
        RemediationStatus.Reopened => "Reopened",
        RemediationStatus.AcceptedRisk => "Accepted risk",
        _ => status.ToString(),
    };

    public static string Label(RemediationPriority priority) => priority switch
    {
        RemediationPriority.Critical => "Critical",
        RemediationPriority.High => "High",
        RemediationPriority.Medium => "Medium",
        RemediationPriority.Low => "Low",
        _ => priority.ToString(),
    };

    /// <summary>Urutan kolom papan dan laporan.</summary>
    public static IReadOnlyList<RemediationStatus> Board { get; } =
    [
        RemediationStatus.Open, RemediationStatus.Reopened, RemediationStatus.InProgress,
        RemediationStatus.PendingVerification, RemediationStatus.Resolved, RemediationStatus.AcceptedRisk,
    ];

    public static bool IsClosed(RemediationStatus status) => status is RemediationStatus.Resolved or RemediationStatus.AcceptedRisk;

    /// <summary>Temuan yang boleh dikaitkan: hanya yang sudah diputuskan manusia sebagai masalah nyata.</summary>
    public static bool CanLink(ValidationStatus status) =>
        status is ValidationStatus.Confirmed or ValidationStatus.RiskAccepted or ValidationStatus.FixedVerified;

    /// <summary>Transisi yang boleh diminta lewat perubahan status biasa (Resolved hanya lewat verifikasi).</summary>
    public static IReadOnlyList<RemediationStatus> NextManual(RemediationStatus from) => from switch
    {
        RemediationStatus.Open => [RemediationStatus.InProgress, RemediationStatus.PendingVerification, RemediationStatus.AcceptedRisk],
        RemediationStatus.Reopened => [RemediationStatus.InProgress, RemediationStatus.PendingVerification, RemediationStatus.AcceptedRisk],
        RemediationStatus.InProgress => [RemediationStatus.PendingVerification, RemediationStatus.AcceptedRisk],
        RemediationStatus.PendingVerification => [RemediationStatus.InProgress, RemediationStatus.AcceptedRisk],
        RemediationStatus.Resolved => [RemediationStatus.Reopened],
        RemediationStatus.AcceptedRisk => [RemediationStatus.Reopened],
        _ => [],
    };

    public static int MinimumReasonLength(RemediationStatus to) =>
        to is RemediationStatus.AcceptedRisk or RemediationStatus.Reopened ? ImportantReasonLength : MinimalReasonLength;

    /// <summary>Memeriksa perubahan status manual. <paramref name="reviewOn"/> wajib untuk risiko diterima.</summary>
    public static void EnsureManualTransition(RemediationStatus from, RemediationStatus to, string? reason, DateOnly? reviewOn, string? riskOwner, DateOnly today)
    {
        if (to == RemediationStatus.Resolved)
        {
            throw new DomainRuleException("The Resolved status is only reached through approved, evidence-backed verification.");
        }
        if (!NextManual(from).Contains(to))
        {
            throw new DomainRuleException($"A change from {Label(from)} to {Label(to)} is not allowed.");
        }
        var min = MinimumReasonLength(to);
        if ((reason?.Trim().Length ?? 0) < min)
        {
            throw new DomainRuleException($"A reason for changing to {Label(to)} must be at least {min} characters.");
        }
        if (to == RemediationStatus.AcceptedRisk)
        {
            if (reviewOn is null || reviewOn <= today)
            {
                throw new DomainRuleException("Accepted risk requires a future review date.");
            }
            if (string.IsNullOrWhiteSpace(riskOwner))
            {
                throw new DomainRuleException("Accepted risk requires a risk owner.");
            }
        }
    }

    /// <summary>
    /// Verifikasi hanya dari Menunggu verifikasi. Persetujuan memerlukan pernyataan ≥20 karakter dan minimal satu bukti
    /// untuk setiap temuan terkait; penolakan mengembalikan item ke Dikerjakan.
    /// </summary>
    public static void EnsureVerification(RemediationStatus from, VerificationOutcome outcome, string statement,
        IReadOnlyCollection<string> linkedFindingIds, IReadOnlyDictionary<string, IReadOnlyCollection<string>> evidenceByFinding)
    {
        ArgumentNullException.ThrowIfNull(linkedFindingIds);
        ArgumentNullException.ThrowIfNull(evidenceByFinding);
        if (from != RemediationStatus.PendingVerification)
        {
            throw new DomainRuleException("Verification is only for items in Pending verification.");
        }
        if ((statement?.Trim().Length ?? 0) < ImportantReasonLength)
        {
            throw new DomainRuleException($"The verification statement must be at least {ImportantReasonLength} characters: say what was checked.");
        }
        if (outcome == VerificationOutcome.Rejected)
        {
            return;
        }
        if (linkedFindingIds.Count == 0)
        {
            throw new DomainRuleException("An item with no linked findings cannot be resolved.");
        }
        var missing = linkedFindingIds.Where(f => !evidenceByFinding.TryGetValue(f, out var ev) || ev.Count == 0).ToList();
        if (missing.Count > 0)
        {
            throw new DomainRuleException($"Every linked finding must have verification evidence ({Counted.Of(missing.Count, "finding")} {(missing.Count == 1 ? "does" : "do")} not yet).");
        }
    }

    public static void EnsureTitle(string? title)
    {
        var t = title?.Trim() ?? string.Empty;
        if (t.Length < 3 || t.Length > MaxTitleLength)
        {
            throw new DomainRuleException($"Remediation item titles must be 3–{MaxTitleLength} characters.");
        }
    }

    public static void EnsureProgress(int percent)
    {
        if (percent is < 0 or > 100)
        {
            throw new DomainRuleException("Progress 0–100%.");
        }
    }

    /// <summary>Progres maksimum yang boleh dicatat sebelum verifikasi disetujui (100% hanya untuk Terselesaikan).</summary>
    public static int MaxProgressBeforeResolution => 99;

    public static bool IsOverdue(RemediationStatus status, DateOnly? due, DateOnly today) => !IsClosed(status) && due is { } d && d < today;
}
