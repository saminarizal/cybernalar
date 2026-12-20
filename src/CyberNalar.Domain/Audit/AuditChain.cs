using System.Security.Cryptography;
using System.Text;

namespace CyberNalar.Domain.Audit;

/// <summary>Satu entri log audit sebelum di-hash.</summary>
public sealed record AuditRecord(string Id, DateTimeOffset OccurredAt, string? ActorUserId, string Action, string ObjectType, string ObjectId, string? ProjectId, string DetailsJson);

/// <summary>
/// Rantai hash log audit: entry_hash = SHA-256(prev_hash ‖ medan kanonis). Mengubah atau menghapus
/// satu entri memutus rantai pada entri berikutnya.
/// </summary>
public static class AuditChain
{
    public static readonly string GenesisHash = new('0', 64);

    public static string ComputeHash(string previousHash, AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var canonical = string.Join('\u001F', previousHash, record.Id, record.OccurredAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture), record.ActorUserId ?? string.Empty, record.Action, record.ObjectType, record.ObjectId, record.ProjectId ?? string.Empty, record.DetailsJson);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    /// <summary>Mengembalikan indeks entri pertama yang rusak, atau null bila rantai utuh.</summary>
    public static int? FindFirstBreak(IReadOnlyList<(AuditRecord Record, string PrevHash, string EntryHash)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var expectedPrev = GenesisHash;
        for (var i = 0; i < entries.Count; i++)
        {
            var (record, prev, hash) = entries[i];
            if (prev != expectedPrev || ComputeHash(prev, record) != hash)
            {
                return i;
            }
            expectedPrev = hash;
        }
        return null;
    }
}
