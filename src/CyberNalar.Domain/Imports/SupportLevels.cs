namespace CyberNalar.Domain.Imports;

/// <summary>
/// Arti tingkat dukungan importer (L0–L3), sama dengan docs/04 §2 dan docs/14. Tingkat menyatakan seberapa lengkap
/// dan teruji pembacaan laporan sebuah format, bukan mutu alatnya atau kebenaran temuannya.
/// </summary>
public static class SupportLevels
{
    public static string Describe(string? level) => level switch
    {
        "L0" => "L0, not recognized: the file is kept as an import record, but its format was not recognized, so no findings were created.",
        "L1" => "L1, generic SARIF: SARIF 2.1.0 from a tool without a profile. Rule, location, and message are read; severity comes from the SARIF level, and CWE only when the file states it.",
        "L2" => "L2, partial or profiled: SARIF from a profiled tool, or the tool's native format tested only with public export samples or covering only some fields.",
        "L3" => "L3, full: the tool's native format; every field CyberNalar uses is tested with reports the tool produced against a test application.",
        _ => "Support level unknown.",
    };
}
