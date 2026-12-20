using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Domain;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Application.Services;

/// <summary>Bukti tambahan dari analis (catatan atau lampiran) dan verifikasi integritas bukti tersimpan.</summary>
public sealed class EvidenceService(IEvidenceRepository evidence, IFindingQueries findings, IContentStore content, IDataChangeNotifier changes)
{
    public async Task AddNoteAsync(string findingId, string note, bool isSensitive, CancellationToken cancellationToken = default)
    {
        var finding = await RequireFindingAsync(findingId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(note))
        {
            throw new DomainRuleException("Isi catatan bukti wajib diisi.");
        }
        if (note.Length > 20000)
        {
            throw new DomainRuleException("Catatan paling banyak 20.000 karakter; lampirkan sebagai berkas bila lebih panjang.");
        }
        await evidence.AddAsync(new NewEvidence(finding.Summary.Id, EvidenceType.Note, note.Trim(), null, null, null, "text/plain", isSensitive), cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("evidence", finding.Summary.ProjectId));
    }

    public async Task AddAttachmentAsync(string findingId, string filePath, string summary, bool isSensitive, CancellationToken cancellationToken = default)
    {
        var finding = await RequireFindingAsync(findingId, cancellationToken).ConfigureAwait(false);
        var stored = await content.ImportAsync(filePath, "evidence", cancellationToken).ConfigureAwait(false);
        var text = string.IsNullOrWhiteSpace(summary) ? stored.OriginalName : summary.Trim();
        await evidence.AddAsync(new NewEvidence(finding.Summary.Id, EvidenceType.Attachment, text, stored.RelativePath, stored.Sha256, stored.SizeBytes, null, isSensitive), cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("evidence", finding.Summary.ProjectId));
    }

    /// <summary>Menghitung ulang hash berkas bukti dan mencatat hasilnya. Bukti tanpa berkas tetap "belum diverifikasi".</summary>
    public async Task<IntegrityStatus> VerifyAsync(string evidenceId, CancellationToken cancellationToken = default)
    {
        var item = await evidence.GetAsync(evidenceId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Bukti tidak ditemukan.");
        if (item.StoredPath is null || item.Sha256 is null)
        {
            return item.Integrity;
        }
        var actual = await content.ComputeHashAsync(item.StoredPath, cancellationToken).ConfigureAwait(false);
        var status = actual == item.Sha256 ? IntegrityStatus.Verified : IntegrityStatus.Failed;
        await evidence.SetIntegrityAsync(item.Id, status, cancellationToken).ConfigureAwait(false);
        return status;
    }

    private async Task<FindingDetail> RequireFindingAsync(string findingId, CancellationToken cancellationToken) =>
        await findings.GetAsync(findingId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Temuan tidak ditemukan.");
}
