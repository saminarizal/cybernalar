using CyberNalar.Domain.Assessments;

namespace CyberNalar.Domain.Authorizations;

/// <summary>
/// Izin asesmen dari pemilik aset (prinsip "hanya asesmen yang diizinkan"). Dokumen izin disimpan
/// sebagai salinan beralamat hash di workspace; basis data hanya menyimpan path relatif dan SHA-256.
/// </summary>
public sealed class AssessmentAuthorization
{
    private AssessmentAuthorization(string id, string projectId, string grantor, string? documentPath, string? documentSha256, DateOnly validFrom, DateOnly validUntil, IReadOnlySet<AssessmentType> types, DateTimeOffset recordedAt, DateTimeOffset? revokedAt)
    {
        Id = id;
        ProjectId = projectId;
        Grantor = grantor;
        DocumentPath = documentPath;
        DocumentSha256 = documentSha256;
        ValidFrom = validFrom;
        ValidUntil = validUntil;
        AssessmentTypes = types;
        RecordedAt = recordedAt;
        RevokedAt = revokedAt;
    }

    public string Id { get; }
    public string ProjectId { get; }
    public string Grantor { get; }
    public string? DocumentPath { get; }
    public string? DocumentSha256 { get; }
    public DateOnly ValidFrom { get; }
    public DateOnly ValidUntil { get; }
    public IReadOnlySet<AssessmentType> AssessmentTypes { get; }
    public DateTimeOffset RecordedAt { get; }
    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public static AssessmentAuthorization Create(string projectId, string grantor, DateOnly validFrom, DateOnly validUntil, IEnumerable<AssessmentType> types, string? documentPath, string? documentSha256, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(types);
        var set = types.ToHashSet();
        if (set.Count == 0)
        {
            throw new DomainRuleException("Pilih minimal satu jenis asesmen yang diizinkan.");
        }
        if (validUntil < validFrom)
        {
            throw new DomainRuleException("Tanggal berakhir izin tidak boleh sebelum tanggal mulai.");
        }
        if ((documentPath is null) != (documentSha256 is null))
        {
            throw new DomainRuleException("Dokumen izin harus disimpan bersama hash SHA-256-nya.");
        }
        if (documentSha256 is not null && !Text.IsSha256Hex(documentSha256))
        {
            throw new DomainRuleException("Hash dokumen izin harus SHA-256 heksadesimal huruf kecil.");
        }
        return new AssessmentAuthorization(Text.NewId(), Text.Required(projectId, "Proyek", 36), Text.Required(grantor, "Pemberi izin", 200), documentPath, documentSha256, validFrom, validUntil, set, now, null);
    }

    public static AssessmentAuthorization Restore(string id, string projectId, string grantor, string? documentPath, string? documentSha256, DateOnly validFrom, DateOnly validUntil, IEnumerable<AssessmentType> types, DateTimeOffset recordedAt, DateTimeOffset? revokedAt) =>
        new(id, projectId, grantor, documentPath, documentSha256, validFrom, validUntil, types.ToHashSet(), recordedAt, revokedAt);

    public bool IsActiveOn(DateOnly date) => !IsRevoked && date >= ValidFrom && date <= ValidUntil;

    public bool Allows(AssessmentType type, DateOnly date) => IsActiveOn(date) && AssessmentTypes.Contains(type);

    /// <summary>Asesmen campuran diizinkan bila minimal satu jenisnya diizinkan.</summary>
    public bool Allows(AssessmentDomain domain, DateOnly date) =>
        domain == AssessmentDomain.Mixed ? IsActiveOn(date) && AssessmentTypes.Count > 0 : Allows((AssessmentType)(int)domain, date);

    public int DaysRemaining(DateOnly today) => ValidUntil.DayNumber - today.DayNumber;

    public void Revoke(DateTimeOffset now)
    {
        if (IsRevoked)
        {
            throw new DomainRuleException("Otorisasi sudah dicabut.");
        }
        RevokedAt = now;
    }
}
