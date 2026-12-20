namespace CyberNalar.Domain.Findings;

/// <summary>
/// Sumbu validasi manusia — satu-satunya status final (docs/03 §4.2, ADR-0019 §6). Nilai disimpan sebagai
/// snake_case di <c>validation_decisions.status</c>. Hasil alat tidak pernah mengubah sumbu ini.
/// </summary>
public enum ValidationStatus
{
    /// <summary>Belum ditinjau analis (keadaan awal setiap temuan hasil impor).</summary>
    NotValidated,

    /// <summary>Sedang ditinjau analis.</summary>
    UnderReview,

    Confirmed,
    FalsePositive,

    /// <summary>Duplikat dari temuan lain di proyek yang sama (temuan utama wajib disebut).</summary>
    Duplicate,

    /// <summary>Perlu investigasi atau bukti tambahan sebelum diputuskan.</summary>
    NeedsMoreEvidence,

    RiskAccepted,
    NotApplicable,
    FixedVerified,
}

/// <summary>Sumbu hipotesis AI — tidak pernah final (docs/03 §4.1).</summary>
public enum HypothesisLabel
{
    LikelyTruePositive,
    LikelyFalsePositive,
    InsufficientEvidence,
    OutOfModelScope,
}

/// <summary>Kontribusi satu fitur/token terhadap keluaran model.</summary>
public sealed record FeatureAttribution(string Feature, double Weight, string Method);

/// <summary>Hipotesis model (ADR-0006): label tegas wajib punya skor dan atribusi SHAP/LIME.</summary>
public sealed record AiHypothesis
{
    private AiHypothesis(HypothesisLabel label, double? score, string modelId, string modelVersion, IReadOnlyList<FeatureAttribution> attributions, DateTimeOffset createdAt)
    {
        Label = label;
        Score = score;
        ModelId = modelId;
        ModelVersion = modelVersion;
        Attributions = attributions;
        CreatedAt = createdAt;
    }

    public HypothesisLabel Label { get; }

    public double? Score { get; }

    public string ModelId { get; }

    public string ModelVersion { get; }

    public IReadOnlyList<FeatureAttribution> Attributions { get; }

    public DateTimeOffset CreatedAt { get; }

    public bool IsDecisive => Label is HypothesisLabel.LikelyTruePositive or HypothesisLabel.LikelyFalsePositive;

    public static AiHypothesis Create(HypothesisLabel label, double? score, string modelId, string modelVersion, IEnumerable<FeatureAttribution>? attributions, DateTimeOffset createdAt)
    {
        if (string.IsNullOrWhiteSpace(modelId) || string.IsNullOrWhiteSpace(modelVersion))
        {
            throw new DomainRuleException("Hipotesis wajib menyebut model dan versinya.");
        }
        if (score is < 0.0 or > 1.0)
        {
            throw new DomainRuleException("Skor hipotesis harus di antara 0 dan 1.");
        }
        var list = attributions?.ToList() ?? new List<FeatureAttribution>();
        if (label is HypothesisLabel.LikelyTruePositive or HypothesisLabel.LikelyFalsePositive)
        {
            if (score is null)
            {
                throw new DomainRuleException("Hipotesis tegas wajib punya skor.");
            }
            if (list.Count == 0)
            {
                throw new DomainRuleException("Hipotesis tegas wajib disertai atribusi SHAP/LIME (ADR-0006).");
            }
        }
        return new AiHypothesis(label, score, modelId, modelVersion, list, createdAt);
    }
}

/// <summary>Keputusan validasi oleh analis. Alasan selalu wajib (docs/03 §4.2).</summary>
public sealed record HumanValidation
{
    private HumanValidation(ValidationStatus status, string reason, string validator, DateTimeOffset validatedAt, IReadOnlyList<string> evidenceIds, string? decisionOwner, DateOnly? reviewOn, string? duplicateOf)
    {
        DuplicateOfFindingId = duplicateOf;
        Status = status;
        Reason = reason;
        Validator = validator;
        ValidatedAt = validatedAt;
        EvidenceIds = evidenceIds;
        DecisionOwner = decisionOwner;
        ReviewOn = reviewOn;
    }

    public ValidationStatus Status { get; }

    public string Reason { get; }

    public string Validator { get; }

    public DateTimeOffset ValidatedAt { get; }

    public IReadOnlyList<string> EvidenceIds { get; }

    /// <summary>Hanya untuk <see cref="ValidationStatus.RiskAccepted"/>.</summary>
    public string? DecisionOwner { get; }

    /// <summary>Tanggal tinjau ulang, hanya untuk <see cref="ValidationStatus.RiskAccepted"/>.</summary>
    public DateOnly? ReviewOn { get; }

    /// <summary>Temuan utama, hanya untuk <see cref="ValidationStatus.Duplicate"/>.</summary>
    public string? DuplicateOfFindingId { get; }

    public static HumanValidation Create(
        ValidationStatus status,
        string reason,
        string validator,
        DateTimeOffset validatedAt,
        IEnumerable<string>? evidenceIds = null,
        string? decisionOwner = null,
        DateOnly? reviewOn = null,
        string? duplicateOfFindingId = null,
        string? findingId = null)
    {
        if (status == ValidationStatus.NotValidated)
        {
            throw new DomainRuleException("'Belum divalidasi' adalah keadaan awal, bukan keputusan validasi.");
        }
        if (string.IsNullOrWhiteSpace(validator))
        {
            throw new DomainRuleException("Nama validator wajib diisi.");
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainRuleException("Alasan validasi wajib diisi.");
        }
        var minimum = ValidationPolicy.MinimumJustificationLength(status);
        if (reason.Trim().Length < minimum)
        {
            throw new DomainRuleException($"Status \"{ValidationPolicy.Label(status)}\" memerlukan justifikasi analis minimal {minimum} karakter.");
        }
        if (status == ValidationStatus.Duplicate)
        {
            if (string.IsNullOrWhiteSpace(duplicateOfFindingId))
            {
                throw new DomainRuleException("Status Duplikat wajib menyebut temuan utama.");
            }
            if (findingId is not null && string.Equals(findingId, duplicateOfFindingId, StringComparison.Ordinal))
            {
                throw new DomainRuleException("Temuan tidak dapat menjadi duplikat dari dirinya sendiri.");
            }
        }
        else if (duplicateOfFindingId is not null)
        {
            throw new DomainRuleException("Temuan utama hanya diisi untuk status Duplikat.");
        }
        var evidence = evidenceIds?.Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.Ordinal).ToList() ?? new List<string>();
        if ((status is ValidationStatus.Confirmed or ValidationStatus.FixedVerified) && evidence.Count == 0)
        {
            throw new DomainRuleException("Status ini wajib merujuk minimal satu bukti.");
        }
        if (status == ValidationStatus.RiskAccepted)
        {
            if (string.IsNullOrWhiteSpace(decisionOwner))
            {
                throw new DomainRuleException("Risiko diterima wajib menyebut pemberi keputusan.");
            }
            if (reviewOn is null || reviewOn.Value <= DateOnly.FromDateTime(validatedAt.UtcDateTime))
            {
                throw new DomainRuleException("Risiko diterima wajib punya tanggal tinjau ulang di masa depan.");
            }
        }
        else if (decisionOwner is not null || reviewOn is not null)
        {
            throw new DomainRuleException("Pemberi keputusan dan tanggal tinjau hanya untuk status Risiko diterima.");
        }
        return new HumanValidation(status, reason.Trim(), validator.Trim(), validatedAt, evidence, decisionOwner?.Trim(), reviewOn, duplicateOfFindingId);
    }
}

/// <summary>
/// Penilaian satu temuan: hipotesis AI dan riwayat validasi manusia disimpan terpisah (ADR-0004).
/// Hipotesis tidak pernah mengubah status validasi.
/// </summary>
public sealed class FindingAssessment(Guid findingId)
{
    private readonly List<HumanValidation> _history = [];

    public Guid FindingId { get; } = findingId;

    public AiHypothesis? Hypothesis { get; private set; }

    public IReadOnlyList<HumanValidation> History => _history;

    public ValidationStatus CurrentStatus => _history.Count == 0 ? ValidationStatus.NotValidated : _history[^1].Status;

    /// <summary>Sudah diputuskan manusia (bukan belum ditinjau, sedang ditinjau, atau perlu investigasi).</summary>
    public bool IsHumanVerified => ValidationPolicy.IsDecided(CurrentStatus);

    public void AttachHypothesis(AiHypothesis hypothesis)
    {
        ArgumentNullException.ThrowIfNull(hypothesis);
        Hypothesis = hypothesis;
    }

    public void Validate(HumanValidation validation)
    {
        ArgumentNullException.ThrowIfNull(validation);
        if (_history.Count > 0 && validation.ValidatedAt < _history[^1].ValidatedAt)
        {
            throw new DomainRuleException("Validasi baru tidak boleh bertanggal sebelum validasi terakhir.");
        }
        ValidationPolicy.EnsureTransition(CurrentStatus, validation.Status);
        _history.Add(validation);
    }
}
