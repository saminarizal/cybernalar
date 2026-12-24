using CyberNalar.Domain.Assessments;
using CyberNalar.Domain.Scopes;

namespace CyberNalar.Domain.Assets;

/// <summary>Status importer untuk satu format hasil alat. Jujur terhadap apa yang sudah dibangun.</summary>
public enum ImporterStatus
{
    /// <summary>Format sudah dirancang (docs/04) tetapi importer belum diimplementasikan.</summary>
    Planned,

    /// <summary>Importer tersedia dan diuji.</summary>
    Available,
}

/// <summary>Satu kemampuan asesmen untuk satu jenis aset: jenis asesmen, format masukan, dan statusnya.</summary>
public sealed record AssessmentCapability(AssessmentType Type, IReadOnlyList<string> InputFormats, ImporterStatus Status, string Note)
{
    /// <summary>Kategori hasil yang dibentuk dari kemampuan ini (statis, kode, dependensi, konfigurasi, web, API, artefak).</summary>
    public string FindingCategory { get; init; } = "";
}

/// <summary>
/// Katalog kemampuan asesmen per jenis aset (ADR-0019 §7). CyberNalar tidak memindai: kemampuan berarti
/// laporan alat pihak ketiga yang dapat diimpor, dinormalkan, dikorelasikan, dan divalidasi untuk aset tersebut.
/// Status <see cref="ImporterStatus.Available"/> hanya untuk format yang importernya diuji dengan fixture nyata
/// (engines/security/tests/fixtures).
/// </summary>
public static class AssessmentCapabilityCatalog
{
    private static readonly string[] SastFormats = ["Semgrep/Opengrep JSON", "Bandit JSON", "CodeQL SARIF", "SARIF 2.1.0"];
    private static readonly string[] ScaFormats = ["Trivy JSON", "OSV-Scanner JSON", "Grype JSON", "pip-audit JSON", "npm audit JSON (v2)", "Dependency-Check JSON", "CycloneDX JSON (SBOM/VDR/VEX)", "SARIF 2.1.0 (Trivy, OSV-Scanner, Grype)"];
    private static readonly string[] ConfigFormats = ["Trivy JSON (misconfig, secret)", "Checkov SARIF", "KICS JSON", "Hadolint JSON", "Gitleaks JSON (secrets)", "SARIF 2.1.0"];
    private static readonly string[] ModelFormats = ["ModelScan JSON", "ModelAudit JSON", "ModelAudit SARIF"];
    private static readonly string[] ZapFormats = ["ZAP traditional-json", "ZAP sarif-json", "Nuclei JSONL", "Burp Suite XML"];
    private static readonly string[] HostFormats = ["Nessus (.nessus)", "OpenVAS XML"];
    private static readonly string[] LlmFormats = ["promptfoo JSON", "garak hitlog (JSONL)"];

    public static IReadOnlyList<AssessmentCapability> For(AssetType type) => type switch
    {
        AssetType.SourceRepository =>
        [
            new(AssessmentType.Sast, SastFormats, ImporterStatus.Available, "Static findings from source code (Semgrep, Bandit, or other SARIF tools).") { FindingCategory = "Static security findings" },
            new(AssessmentType.Sca, ScaFormats, ImporterStatus.Available, "Dependency vulnerabilities declared in the repository.") { FindingCategory = "Dependency vulnerabilities" },
            new(AssessmentType.Configuration, ConfigFormats, ImporterStatus.Available, "Dockerfiles, Kubernetes manifests, IaC, and embedded secrets.") { FindingCategory = "Security configuration" },
            new(AssessmentType.Sca, ModelFormats, ImporterStatus.Available, "Serialized ML model files in the repository (pickle and similar) checked for unsafe operations.") { FindingCategory = "ML model files" },
        ],
        AssetType.WebApplication =>
        [
            new(AssessmentType.Dast, ZapFormats, ImporterStatus.Available, "ZAP, Nuclei, or Burp report you ran yourself on an authorized application in a test environment.") { FindingCategory = "Dynamic security findings" },
            new(AssessmentType.Dast, HostFormats, ImporterStatus.Available, "Nessus or OpenVAS scan of the authorized host that serves the application.") { FindingCategory = "Host and service findings" },
        ],
        AssetType.Api =>
        [
            new(AssessmentType.Dast, ZapFormats, ImporterStatus.Available, "ZAP or Nuclei report against an authorized API URL (e.g. after importing the OpenAPI definition into ZAP).") { FindingCategory = "API security" },
            new(AssessmentType.Dast, LlmFormats, ImporterStatus.Available, "promptfoo or garak results against an authorized LLM endpoint (prompt injection, data leakage).") { FindingCategory = "LLM application security" },
            new(AssessmentType.Sast, SastFormats, ImporterStatus.Available, "When the API source code is also assessed.") { FindingCategory = "API security (code)" },
        ],
        AssetType.DependencyManifest =>
        [
            new(AssessmentType.Sca, ScaFormats, ImporterStatus.Available, "requirements.txt, package-lock.json, packages.lock.json, and other lockfiles supported by the tools.") { FindingCategory = "Dependency vulnerabilities" },
        ],
        AssetType.DesktopArtifact =>
        [
            new(AssessmentType.DesktopArtifact, ScaFormats, ImporterStatus.Available, "Third-party components inside an extracted artifact (trivy fs / osv-scanner on the extracted folder).") { FindingCategory = "Desktop artifact findings" },
            new(AssessmentType.Configuration, ConfigFormats, ImporterStatus.Available, "Secrets and configuration packaged inside the artifact.") { FindingCategory = "Desktop artifact findings" },
            new(AssessmentType.DesktopArtifact, ModelFormats, ImporterStatus.Available, "ML model files shipped inside the artifact.") { FindingCategory = "Desktop artifact findings" },
        ],
        AssetType.Configuration =>
        [
            new(AssessmentType.Configuration, ConfigFormats, ImporterStatus.Available, "Server, container, or cloud configuration files.") { FindingCategory = "Security configuration" },
        ],
        _ => [],
    };

    /// <summary>Jenis pola cakupan yang cocok untuk jenis aset.</summary>
    public static IReadOnlyList<ScopePatternKind> PatternKindsFor(AssetType type) => type switch
    {
        AssetType.SourceRepository or AssetType.Configuration => [ScopePatternKind.PathGlob],
        AssetType.WebApplication or AssetType.Api => [ScopePatternKind.UrlPrefix, ScopePatternKind.Host],
        AssetType.DependencyManifest => [ScopePatternKind.Package, ScopePatternKind.PathGlob],
        AssetType.DesktopArtifact => [ScopePatternKind.ArtifactHash, ScopePatternKind.PathGlob],
        _ => [],
    };

    public static string Label(AssetType type) => type switch
    {
        AssetType.SourceRepository => "Source code repository",
        AssetType.WebApplication => "Web application",
        AssetType.Api => "API",
        AssetType.DependencyManifest => "Dependency manifest",
        AssetType.DesktopArtifact => "Desktop application artifact",
        AssetType.Configuration => "Configuration",
        _ => type.ToString(),
    };
}
