using System.Text.Json;
using System.Text.Json.Serialization;

namespace CyberNalar.Application.Engine;

/// <summary>Versi kontrak IPC untuk impor (contracts/ipc/v1, ADR-0016). 1.3 aditif: format alat 0.2.0.</summary>
public static class EngineContract
{
    public const string Version = "1.3";
}

/// <summary>POST /v1/jobs untuk <c>import.parse</c>. <c>job_id</c> dibuat .NET dan menjadi kunci idempotensi.</summary>
public sealed record EngineImportJobRequest(
    [property: JsonPropertyName("contract")] string Contract,
    [property: JsonPropertyName("job_id")] string JobId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("payload")] ImportParsePayload Payload);

public sealed record ImportParsePayload(
    [property: JsonPropertyName("source_path")] string SourcePath,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("expected_format")] string ExpectedFormat,
    [property: JsonPropertyName("limits")] ImportLimits Limits,
    [property: JsonPropertyName("path_bases")] IReadOnlyList<string> PathBases);

/// <summary>Batas parsing (docs/04 §5). Nilai bawaan: 200 MB, 500.000 hasil, kedalaman 64.</summary>
public sealed record ImportLimits(
    [property: JsonPropertyName("max_bytes")] long MaxBytes,
    [property: JsonPropertyName("max_results")] int MaxResults,
    [property: JsonPropertyName("max_json_depth")] int MaxJsonDepth)
{
    public static ImportLimits Default { get; } = new(200L * 1024 * 1024, 500_000, 64);
}

/// <summary>GET /v1/jobs/{id}. Untuk job impor, <see cref="Result"/> berisi <see cref="ImportParseResult"/>.</summary>
public sealed record EngineJobStatus(
    [property: JsonPropertyName("contract")] string Contract,
    [property: JsonPropertyName("job_id")] string JobId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("stage")] string? Stage,
    [property: JsonPropertyName("progress")] EngineJobProgress? Progress,
    [property: JsonPropertyName("result")] ImportParseResult? Result,
    [property: JsonPropertyName("result_ref")] EngineResultRef? ResultRef,
    [property: JsonPropertyName("error")] EngineProblem? Error)
{
    public bool IsTerminal => Status is "succeeded" or "failed" or "cancelled";
}

public sealed record EngineJobProgress(
    [property: JsonPropertyName("done")] int Done,
    [property: JsonPropertyName("total")] int? Total);

public sealed record EngineResultRef(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("size_bytes")] long SizeBytes);

/// <summary>RFC 9457 problem details dari engine. <c>detail</c> dijamin tanpa rahasia dan path absolut.</summary>
public sealed record EngineProblem(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("detail")] string? Detail,
    [property: JsonPropertyName("json_pointer")] string? JsonPointer,
    [property: JsonPropertyName("retriable")] bool Retriable)
{
    public string Describe() => string.IsNullOrWhiteSpace(Detail) ? Title : $"{Title}: {Detail}";
}

public sealed record ImportParseResult(
    [property: JsonPropertyName("source")] ImportSourceInfo Source,
    [property: JsonPropertyName("raw_results")] IReadOnlyList<RawResultDto> RawResults,
    [property: JsonPropertyName("candidate_findings")] IReadOnlyList<CandidateFindingDto> CandidateFindings,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings);

public sealed record ImportSourceInfo(
    [property: JsonPropertyName("detected_format")] string DetectedFormat,
    [property: JsonPropertyName("support_level")] string SupportLevel,
    [property: JsonPropertyName("tool_name")] string? ToolName,
    [property: JsonPropertyName("tool_version")] string? ToolVersion,
    [property: JsonPropertyName("parser_version")] string ParserVersion,
    [property: JsonPropertyName("sha256_verified")] bool Sha256Verified);

public sealed record LocationDto(
    [property: JsonPropertyName("uri")] string? Uri,
    [property: JsonPropertyName("start_line")] int? StartLine,
    [property: JsonPropertyName("start_column")] int? StartColumn,
    [property: JsonPropertyName("end_line")] int? EndLine,
    [property: JsonPropertyName("end_column")] int? EndColumn);

public sealed record PackageDto(
    [property: JsonPropertyName("ecosystem")] string? Ecosystem,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("version")] string? Version,
    [property: JsonPropertyName("fixed_version")] string? FixedVersion,
    [property: JsonPropertyName("manifest")] string? Manifest);

public sealed record WebDto(
    [property: JsonPropertyName("method")] string? Method,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("param")] string? Param);

public sealed record RawResultDto(
    [property: JsonPropertyName("json_pointer")] string JsonPointer,
    [property: JsonPropertyName("tool_name")] string? ToolName,
    [property: JsonPropertyName("rule_id")] string? RuleId,
    [property: JsonPropertyName("reported_level")] string? ReportedLevel,
    [property: JsonPropertyName("reported_severity")] string ReportedSeverity,
    [property: JsonPropertyName("reported_confidence")] string? ReportedConfidence,
    [property: JsonPropertyName("finding_type")] string? FindingType,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("message")] string? Message,
    [property: JsonPropertyName("snippet")] string? Snippet,
    [property: JsonPropertyName("help_uri")] string? HelpUri,
    [property: JsonPropertyName("location")] LocationDto? Location,
    [property: JsonPropertyName("package")] PackageDto? Package,
    [property: JsonPropertyName("web")] WebDto? Web,
    [property: JsonPropertyName("cwe_ids")] IReadOnlyList<int> CweIds,
    [property: JsonPropertyName("vuln_ids")] IReadOnlyList<string> VulnIds,
    [property: JsonPropertyName("secret_masked")] bool SecretMasked,
    [property: JsonPropertyName("tool_fingerprint")] string? ToolFingerprint,
    [property: JsonPropertyName("tool_status")] string? ToolStatus,
    [property: JsonPropertyName("raw_sha256")] string RawSha256,
    [property: JsonPropertyName("raw_json")] JsonElement RawJson);

public sealed record CandidateFindingDto(
    [property: JsonPropertyName("fingerprint")] string Fingerprint,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("finding_type")] string FindingType,
    [property: JsonPropertyName("cwe_ids")] IReadOnlyList<int> CweIds,
    [property: JsonPropertyName("vuln_ids")] IReadOnlyList<string> VulnIds,
    [property: JsonPropertyName("raw_pointers")] IReadOnlyList<string> RawPointers,
    [property: JsonPropertyName("correlation_rule")] string CorrelationRule,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("confidence")] string? Confidence,
    [property: JsonPropertyName("tools")] IReadOnlyList<string> Tools,
    [property: JsonPropertyName("location")] LocationDto? Location,
    [property: JsonPropertyName("package")] PackageDto? Package,
    [property: JsonPropertyName("web")] WebDto? Web);

/// <summary>GET /v1/tools: ketersediaan alat eksternal. Engine tidak menjalankan pemindaian.</summary>
public sealed record ToolInventory(
    [property: JsonPropertyName("platform")] string Platform,
    [property: JsonPropertyName("orchestration")] string Orchestration,
    [property: JsonPropertyName("tools")] IReadOnlyList<ToolInfo> Tools,
    [property: JsonPropertyName("formats")] IReadOnlyList<ImportFormatInfo> Formats)
{
    /// <summary>1.4: alat yang diunduh dan diverifikasi CyberNalar untuk pemindaian otomatis (ADR-0025).</summary>
    [JsonPropertyName("managed")]
    public IReadOnlyList<CyberNalar.Application.Scans.ManagedToolInfo> Managed { get; init; } = [];
}

public sealed record ToolInfo(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("categories")] IReadOnlyList<string> Categories,
    [property: JsonPropertyName("license")] string License,
    [property: JsonPropertyName("import_formats")] IReadOnlyList<string> ImportFormats,
    [property: JsonPropertyName("export_hint")] string? ExportHint,
    [property: JsonPropertyName("platforms")] string? Platforms,
    [property: JsonPropertyName("installed")] bool Installed,
    [property: JsonPropertyName("executable")] string? Executable,
    [property: JsonPropertyName("version")] string? Version,
    [property: JsonPropertyName("version_probed")] bool VersionProbed,
    [property: JsonPropertyName("note")] string? Note);

public sealed record ImportFormatInfo(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("tool")] string Tool,
    [property: JsonPropertyName("support_level")] string SupportLevel,
    [property: JsonPropertyName("produced_by")] string? ProducedBy);

public sealed record WorkspaceRootRequest([property: JsonPropertyName("root")] string Root);

[JsonSerializable(typeof(EngineImportJobRequest))]
[JsonSerializable(typeof(EngineJobStatus))]
[JsonSerializable(typeof(EngineProblem))]
[JsonSerializable(typeof(ImportParseResult))]
[JsonSerializable(typeof(ToolInventory))]
[JsonSerializable(typeof(WorkspaceRootRequest))]
public sealed partial class EngineImportJsonContext : JsonSerializerContext
{
}

/// <summary>Galat terstruktur dari API job engine (problem RFC 9457).</summary>
public sealed class EngineProblemException : Exception
{
    public EngineProblemException()
    {
        Problem = new EngineProblem("urn:cybernalar:ipc:internal", "Engine error", 500, "internal", null, null, false);
    }

    public EngineProblemException(string message)
        : base(message)
    {
        Problem = new EngineProblem("urn:cybernalar:ipc:internal", message, 500, "internal", null, null, false);
    }

    public EngineProblemException(string message, Exception innerException)
        : base(message, innerException)
    {
        Problem = new EngineProblem("urn:cybernalar:ipc:internal", message, 500, "internal", null, null, false);
    }

    public EngineProblemException(EngineProblem problem)
        : base(problem?.Describe())
    {
        Problem = problem ?? throw new ArgumentNullException(nameof(problem));
    }

    public EngineProblem Problem { get; }
}
