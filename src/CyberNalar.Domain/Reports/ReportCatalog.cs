namespace CyberNalar.Domain.Reports;

/// <summary>Tujuh belas bagian laporan asesmen keamanan, dalam urutan tampil.</summary>
public enum ReportSection
{
    Cover = 1,
    ExecutiveSummary,
    Objectives,
    AuthorizedScope,
    Methodology,
    ToolsAndModels,
    FindingsSummary,
    SeverityDistribution,
    DetailedFindings,
    SupportingEvidence,
    AiDisclosure,
    ValidationDecisions,
    RiskPrioritization,
    Remediation,
    Limitations,
    Conclusion,
    References,
}

public enum ReportTemplate
{
    Technical,
    Executive,
    Remediation,
    ResearchAppendix,
}

public enum ReportFormat
{
    Pdf,
    Docx,
    Json,
    Csv,
}

/// <summary>Kelompok temuan di laporan; menentukan label dan bagian tempat temuan muncul.</summary>
public enum ReportFindingGroup
{
    /// <summary>Diputuskan manusia sebagai masalah nyata (terkonfirmasi, risiko diterima, perbaikan terverifikasi).</summary>
    Validated,

    /// <summary>Diputuskan manusia bukan masalah (positif palsu, duplikat, tidak berlaku).</summary>
    Rejected,

    /// <summary>Belum diputuskan manusia; hanya hasil alat dan/atau hipotesis AI.</summary>
    Unverified,
}

/// <summary>Templat bawaan: bagian bawaan, judul, dan nama berkas (ADR-0023).</summary>
public static class ReportCatalog
{
    public static IReadOnlyList<ReportSection> AllSections { get; } = Enum.GetValues<ReportSection>();

    /// <summary>Bagian yang selalu ada: sampul, batasan, dan pengungkapan AI tidak dapat dimatikan.</summary>
    public static IReadOnlySet<ReportSection> Mandatory { get; } = new HashSet<ReportSection>
    {
        ReportSection.Cover, ReportSection.AiDisclosure, ReportSection.Limitations,
    };

    public static IReadOnlyList<ReportSection> DefaultSections(ReportTemplate template) => template switch
    {
        ReportTemplate.Technical => AllSections,
        ReportTemplate.Executive =>
        [
            ReportSection.Cover, ReportSection.ExecutiveSummary, ReportSection.Objectives, ReportSection.AuthorizedScope,
            ReportSection.FindingsSummary, ReportSection.SeverityDistribution, ReportSection.AiDisclosure,
            ReportSection.RiskPrioritization, ReportSection.Remediation, ReportSection.Limitations, ReportSection.Conclusion,
        ],
        ReportTemplate.Remediation =>
        [
            ReportSection.Cover, ReportSection.FindingsSummary, ReportSection.DetailedFindings, ReportSection.SupportingEvidence,
            ReportSection.AiDisclosure, ReportSection.RiskPrioritization, ReportSection.Remediation, ReportSection.Limitations,
            ReportSection.References,
        ],
        ReportTemplate.ResearchAppendix =>
        [
            ReportSection.Cover, ReportSection.Methodology, ReportSection.ToolsAndModels, ReportSection.FindingsSummary,
            ReportSection.SeverityDistribution, ReportSection.AiDisclosure, ReportSection.ValidationDecisions,
            ReportSection.RiskPrioritization, ReportSection.Limitations, ReportSection.References,
        ],
        _ => AllSections,
    };

    public static string Label(ReportTemplate template) => template switch
    {
        ReportTemplate.Technical => "Laporan teknis lengkap",
        ReportTemplate.Executive => "Ringkasan eksekutif",
        ReportTemplate.Remediation => "Rencana remediasi untuk pengembang",
        ReportTemplate.ResearchAppendix => "Lampiran riset (metode, AI, validasi)",
        _ => template.ToString(),
    };

    public static string Label(ReportFormat format) => format switch
    {
        ReportFormat.Pdf => "PDF",
        ReportFormat.Docx => "Word (DOCX)",
        ReportFormat.Json => "JSON (data terstruktur)",
        ReportFormat.Csv => "CSV (tabel temuan)",
        _ => format.ToString(),
    };

    public static string Extension(ReportFormat format) => format switch
    {
        ReportFormat.Pdf => ".pdf",
        ReportFormat.Docx => ".docx",
        ReportFormat.Json => ".json",
        ReportFormat.Csv => ".csv",
        _ => ".bin",
    };

    public static string Title(ReportSection section) => section switch
    {
        ReportSection.Cover => "Sampul",
        ReportSection.ExecutiveSummary => "Ringkasan eksekutif",
        ReportSection.Objectives => "Tujuan asesmen",
        ReportSection.AuthorizedScope => "Cakupan asesmen yang diotorisasi",
        ReportSection.Methodology => "Metodologi asesmen",
        ReportSection.ToolsAndModels => "Versi alat dan model AI",
        ReportSection.FindingsSummary => "Ringkasan temuan",
        ReportSection.SeverityDistribution => "Distribusi severity",
        ReportSection.DetailedFindings => "Rincian temuan keamanan",
        ReportSection.SupportingEvidence => "Bukti pendukung",
        ReportSection.AiDisclosure => "Pengungkapan analisis AI",
        ReportSection.ValidationDecisions => "Keputusan validasi manusia",
        ReportSection.RiskPrioritization => "Prioritas risiko",
        ReportSection.Remediation => "Rekomendasi remediasi",
        ReportSection.Limitations => "Batasan asesmen",
        ReportSection.Conclusion => "Kesimpulan",
        ReportSection.References => "Referensi",
        _ => section.ToString(),
    };

    public static string Label(ReportFindingGroup group) => group switch
    {
        ReportFindingGroup.Validated => "Tervalidasi manusia",
        ReportFindingGroup.Rejected => "Ditolak analis",
        ReportFindingGroup.Unverified => "Belum diverifikasi",
        _ => group.ToString(),
    };

    /// <summary>Normalisasi pilihan bagian: urut, tanpa duplikat, bagian wajib selalu ada.</summary>
    public static IReadOnlyList<ReportSection> Normalize(IEnumerable<ReportSection> selected) =>
        selected.Concat(Mandatory).Distinct().Order().ToList();
}
