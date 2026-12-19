namespace CyberNalar.Domain.Engagements;

/// <summary>
/// Catatan otorisasi penilaian (prinsip 6, docs/03 §1). Disimpan sebagai rujukan, bukan berkas dokumen itu sendiri.
/// </summary>
public sealed record AuthorizationRecord
{
    private AuthorizationRecord(string grantedBy, string documentReference, DateOnly validFrom, DateOnly validUntil)
    {
        GrantedBy = grantedBy;
        DocumentReference = documentReference;
        ValidFrom = validFrom;
        ValidUntil = validUntil;
    }

    /// <summary>Pihak yang memberi izin (mis. pemilik aplikasi atau pejabat yang berwenang).</summary>
    public string GrantedBy { get; }

    /// <summary>Rujukan dokumen izin (nomor surat, tiket, atau kontrak).</summary>
    public string DocumentReference { get; }

    public DateOnly ValidFrom { get; }

    public DateOnly ValidUntil { get; }

    public static AuthorizationRecord Create(string grantedBy, string documentReference, DateOnly validFrom, DateOnly validUntil)
    {
        if (string.IsNullOrWhiteSpace(grantedBy))
        {
            throw new DomainRuleException("Pemberi izin wajib diisi.");
        }
        if (string.IsNullOrWhiteSpace(documentReference))
        {
            throw new DomainRuleException("Rujukan dokumen izin wajib diisi.");
        }
        if (validUntil < validFrom)
        {
            throw new DomainRuleException("Tanggal berakhir izin tidak boleh sebelum tanggal mulai.");
        }
        return new AuthorizationRecord(grantedBy.Trim(), documentReference.Trim(), validFrom, validUntil);
    }

    public bool Covers(DateOnly date) => date >= ValidFrom && date <= ValidUntil;
}

/// <summary>
/// Penugasan: wadah wajib untuk setiap impor (docs/03 §5 aturan 3). Tanpa penugasan yang izinnya berlaku,
/// tidak ada temuan yang boleh dibuat.
/// </summary>
public sealed class Engagement
{
    private Engagement(Guid id, string name, string applicationOwner, AuthorizationRecord authorization, IReadOnlyList<string> scope)
    {
        Id = id;
        Name = name;
        ApplicationOwner = applicationOwner;
        Authorization = authorization;
        Scope = scope;
    }

    public Guid Id { get; }

    public string Name { get; }

    public string ApplicationOwner { get; }

    public AuthorizationRecord Authorization { get; }

    /// <summary>Cakupan yang diizinkan: root repo, host, atau prefiks URL.</summary>
    public IReadOnlyList<string> Scope { get; }

    public bool IsArchived { get; private set; }

    public static Engagement Create(string name, string applicationOwner, AuthorizationRecord authorization, IEnumerable<string> scope)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(scope);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainRuleException("Nama penugasan wajib diisi.");
        }
        if (string.IsNullOrWhiteSpace(applicationOwner))
        {
            throw new DomainRuleException("Pemilik aplikasi wajib diisi.");
        }
        var entries = scope.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (entries.Count == 0)
        {
            throw new DomainRuleException("Cakupan penugasan wajib berisi minimal satu entri.");
        }
        return new Engagement(Guid.NewGuid(), name.Trim(), applicationOwner.Trim(), authorization, entries);
    }

    /// <summary>Impor hanya diterima bila penugasan aktif dan izinnya berlaku pada tanggal tersebut.</summary>
    public bool AcceptsImportOn(DateOnly date) => !IsArchived && Authorization.Covers(date);

    public void Archive() => IsArchived = true;
}
