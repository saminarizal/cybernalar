using System.Text.Json.Serialization;
using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Assets;

namespace CyberNalar.Application.Scans;

/// <summary>Alat pemindai yang dijalankan CyberNalar (ADR-0025). Id sama dengan id di manifest engine.</summary>
public sealed record ScannerInfo(string Id, string Name, ScanKind Kind, string Purpose, string ExpectedFormat);

public enum ScanKind
{
    /// <summary>Folder kode lokal: SAST, rahasia, dependensi.</summary>
    Code,

    /// <summary>URL aplikasi berjalan: DAST pasif.</summary>
    Web,
}

public static class ScannerCatalog
{
    public static IReadOnlyList<ScannerInfo> All { get; } =
    [
        new("opengrep", "Opengrep", ScanKind.Code, "Static analysis of source code", "semgrep-json"),
        new("gitleaks", "Gitleaks", ScanKind.Code, "Secrets in files (values are redacted)", "gitleaks-json"),
        new("trivy", "Trivy", ScanKind.Code, "Vulnerable packages and misconfiguration", "trivy-json"),
        new("osv-scanner", "OSV-Scanner", ScanKind.Code, "Dependencies against the OSV database", "osv-json"),
        new("zap", "ZAP", ScanKind.Web, "Passive web scan: crawl and observe, no attacks", "zap-json"),
        new("nuclei", "Nuclei", ScanKind.Web, "Non-intrusive templates (no fuzzing, brute force or exploits)", "nuclei-jsonl"),
    ];

    public static ScannerInfo Get(string id) => All.FirstOrDefault(s => s.Id == id) ?? throw new ArgumentException($"Unknown scanner {id}.", nameof(id));

    /// <summary>Jenis pemindaian yang cocok untuk aset, atau null bila aset tidak dapat dipindai otomatis.</summary>
    public static ScanKind? KindFor(AssetType type) => type switch
    {
        AssetType.SourceRepository or AssetType.DependencyManifest or AssetType.Configuration => ScanKind.Code,
        AssetType.WebApplication or AssetType.Api => ScanKind.Web,
        _ => null,
    };

    public static IReadOnlyList<ScannerInfo> For(AssetType type) =>
        KindFor(type) is { } kind ? All.Where(s => s.Kind == kind).ToList() : [];

    /// <summary>Alat untuk aset dan jenis asesmen: SAST, SCA, dan konfigurasi tidak dicampur kecuali asesmen Mixed.</summary>
    public static IReadOnlyList<ScannerInfo> For(AssetType type, AssessmentDomain domain) =>
        For(type).Where(s => domain switch
        {
            AssessmentDomain.Sast => s.Id is "opengrep" or "gitleaks",
            AssessmentDomain.Sca => s.Id is "trivy" or "osv-scanner",
            AssessmentDomain.Configuration => s.Id is "trivy" or "gitleaks",
            AssessmentDomain.Dast => s.Kind == ScanKind.Web,
            _ => true,
        }).ToList();
}

/// <summary>Izin jaringan per proyek (tabel project_scan_settings). Semua bawaan mati.</summary>
public sealed record ProjectScanSettings(string ProjectId, bool AllowTargetNetwork, bool AllowToolData, bool AllowOsvApi, bool AllowResilience = false)
{
    public static ProjectScanSettings Default(string projectId) => new(projectId, false, false, false, false);
}

public sealed record NewScanRun(string Id, string ProjectId, string AssessmentId, string AssetId, string ToolId, string Target,
    IReadOnlyList<string> NetworkHosts, DateTimeOffset StartedAt);

public sealed record ScanRunFinish(string Id, string ProjectId, string Status, string? ToolVersion, string? ToolSha256, int? ExitCode,
    double? DurationSeconds, string? SourceId, string? FailureReason, DateTimeOffset FinishedAt);

public sealed record ScanRunView(string Id, string ToolId, string Target, string Status, string? ToolVersion, int? ExitCode,
    double? DurationSeconds, string? FailureReason, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt);

public interface IScanRepository
{
    Task<ProjectScanSettings> GetSettingsAsync(string projectId, CancellationToken cancellationToken = default);

    /// <summary>Menyimpan izin dan entri audit <c>scan.settings_changed</c> dalam satu transaksi.</summary>
    Task SaveSettingsAsync(ProjectScanSettings settings, CancellationToken cancellationToken = default);

    /// <summary>Mencatat awal proses alat dan entri audit <c>scan.started</c>.</summary>
    Task StartAsync(NewScanRun run, CancellationToken cancellationToken = default);

    /// <summary>Mencatat akhir proses alat dan entri audit <c>scan.finished</c>.</summary>
    Task FinishAsync(ScanRunFinish finish, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScanRunView>> ListAsync(string assessmentId, CancellationToken cancellationToken = default);
}

// ---------------------------------------------------------------- DTO engine (kontrak 1.4)

public sealed record ManagedToolInfo(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("license")] string License,
    [property: JsonPropertyName("available")] bool Available,
    [property: JsonPropertyName("installed")] bool Installed,
    [property: JsonPropertyName("download_bytes")] long? DownloadBytes,
    [property: JsonPropertyName("sha256")] string? Sha256,
    [property: JsonPropertyName("data_hosts")] IReadOnlyList<string> DataHosts,
    [property: JsonPropertyName("requires")] IReadOnlyList<string> Requires);

public sealed record ScanOutput(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("expected_format")] string ExpectedFormat);

public sealed record ScanToolRef(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("sha256")] string Sha256);

public sealed record ScanRunResult(
    [property: JsonPropertyName("tool")] ScanToolRef Tool,
    [property: JsonPropertyName("exit_code")] int ExitCode,
    [property: JsonPropertyName("duration_s")] double DurationSeconds,
    [property: JsonPropertyName("outputs")] IReadOnlyList<ScanOutput> Outputs,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings,
    [property: JsonPropertyName("stderr_tail")] string StderrTail);
