using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Engine;

namespace CyberNalar.Application.Imports;

/// <summary>Sumber impor baru (status antre) beserta job engine-nya.</summary>
public sealed record NewImportSource(
    string SourceId,
    string JobId,
    string AssessmentId,
    string ProjectId,
    string AssetId,
    StoredFile File,
    string EngineVersion,
    string RequestSha256,
    DateTimeOffset StartedAt);

/// <summary>Hasil engine yang siap disimpan dalam satu transaksi.</summary>
public sealed record ImportCompletion(
    string SourceId,
    string JobId,
    string AssessmentId,
    string ProjectId,
    string AssetId,
    ImportSourceInfo Source,
    ImportPlan Plan,
    IReadOnlyList<string> Warnings,
    DateTimeOffset FinishedAt);

/// <summary>Ringkasan satu impor yang selesai.</summary>
public sealed record ImportOutcome(
    string SourceId,
    string DetectedFormat,
    string SupportLevel,
    string? ToolName,
    string? ToolVersion,
    int RawCount,
    int InScopeCount,
    int QuarantinedCount,
    int NewFindingCount,
    int MergedFindingCount,
    IReadOnlyList<string> Warnings);

/// <summary>Riwayat impor untuk halaman riwayat asesmen.</summary>
public sealed record ImportSourceSummary(
    string Id,
    string AssessmentId,
    string AssessmentName,
    string ProjectId,
    string? AssetName,
    string OriginalFilename,
    string Sha256,
    long SizeBytes,
    string DetectedFormat,
    string? SupportLevel,
    string? ToolName,
    string? ToolVersion,
    string? ParserVersion,
    string EngineVersion,
    string Status,
    string? FailureReason,
    int? RawCount,
    int? InScopeCount,
    int? QuarantinedCount,
    int? NewFindingCount,
    int? MergedFindingCount,
    IReadOnlyList<string> Warnings,
    DateTimeOffset ImportedAt,
    DateTimeOffset? FinishedAt,
    bool Withdrawn);

/// <summary>Penyimpanan proses impor. Setiap perubahan status ditulis bersama entri audit.</summary>
public interface IImportRepository
{
    /// <summary>Impor aktif (bukan gagal/batal/ditarik) dengan berkas yang sama di asesmen ini.</summary>
    Task<ImportSourceSummary?> FindActiveDuplicateAsync(string assessmentId, string sha256, CancellationToken cancellationToken = default);

    Task CreateSourceAsync(NewImportSource source, CancellationToken cancellationToken = default);

    Task SetStageAsync(string sourceId, string stage, CancellationToken cancellationToken = default);

    Task FailAsync(string sourceId, string jobId, string projectId, bool cancelled, string code, string reason, DateTimeOffset finishedAt, CancellationToken cancellationToken = default);

    /// <summary>Menyimpan hasil mentah, membuat atau menggabungkan temuan, bukti impor, CWE/CVE, dan audit.</summary>
    Task<ImportOutcome> CompleteAsync(ImportCompletion completion, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ImportSourceSummary>> ListSourcesAsync(string? projectId, string? assessmentId, CancellationToken cancellationToken = default);
}

/// <summary>Kegagalan impor yang aman ditampilkan (tanpa isi berkas atau rahasia).</summary>
public sealed class ImportFailedException : Exception
{
    public ImportFailedException()
    {
        Code = "internal";
    }

    public ImportFailedException(string message)
        : base(message)
    {
        Code = "internal";
    }

    public ImportFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = "internal";
    }

    public ImportFailedException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}
