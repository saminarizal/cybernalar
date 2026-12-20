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
    private static readonly string[] SastFormats = ["Semgrep/Opengrep JSON", "Bandit JSON", "SARIF 2.1.0"];
    private static readonly string[] ScaFormats = ["Trivy JSON", "OSV-Scanner JSON", "SARIF 2.1.0 (Trivy, OSV-Scanner)"];
    private static readonly string[] ConfigFormats = ["Trivy JSON (misconfig, secret)", "SARIF 2.1.0"];
    private static readonly string[] ZapFormats = ["ZAP traditional-json", "ZAP sarif-json"];

    public static IReadOnlyList<AssessmentCapability> For(AssetType type) => type switch
    {
        AssetType.SourceRepository =>
        [
            new(AssessmentType.Sast, SastFormats, ImporterStatus.Available, "Temuan statis dari kode sumber (Semgrep, Bandit, atau alat SARIF lain).") { FindingCategory = "Temuan keamanan statis" },
            new(AssessmentType.Sca, ScaFormats, ImporterStatus.Available, "Kerentanan dependensi yang dideklarasikan di repositori.") { FindingCategory = "Kerentanan dependensi" },
            new(AssessmentType.Configuration, ConfigFormats, ImporterStatus.Available, "Dockerfile, manifest Kubernetes, IaC, dan rahasia tertanam.") { FindingCategory = "Konfigurasi keamanan" },
        ],
        AssetType.WebApplication =>
        [
            new(AssessmentType.Dast, ZapFormats, ImporterStatus.Available, "Laporan ZAP yang Anda jalankan sendiri pada aplikasi berizin di lingkungan uji.") { FindingCategory = "Temuan keamanan dinamis" },
        ],
        AssetType.Api =>
        [
            new(AssessmentType.Dast, ZapFormats, ImporterStatus.Available, "Laporan ZAP terhadap URL API berizin (mis. setelah impor definisi OpenAPI di ZAP).") { FindingCategory = "Keamanan API" },
            new(AssessmentType.Sast, SastFormats, ImporterStatus.Available, "Bila kode sumber API ikut diases.") { FindingCategory = "Keamanan API (kode)" },
        ],
        AssetType.DependencyManifest =>
        [
            new(AssessmentType.Sca, ScaFormats, ImporterStatus.Available, "requirements.txt, package-lock.json, packages.lock.json, dan lockfile lain yang didukung alat.") { FindingCategory = "Kerentanan dependensi" },
        ],
        AssetType.DesktopArtifact =>
        [
            new(AssessmentType.DesktopArtifact, ScaFormats, ImporterStatus.Available, "Komponen pihak ketiga di dalam artefak yang sudah diekstrak (trivy fs / osv-scanner pada folder hasil ekstraksi).") { FindingCategory = "Temuan artefak desktop" },
            new(AssessmentType.Configuration, ConfigFormats, ImporterStatus.Available, "Rahasia dan konfigurasi yang ikut terkemas di artefak.") { FindingCategory = "Temuan artefak desktop" },
        ],
        AssetType.Configuration =>
        [
            new(AssessmentType.Configuration, ConfigFormats, ImporterStatus.Available, "Berkas konfigurasi server, kontainer, atau cloud.") { FindingCategory = "Konfigurasi keamanan" },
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
        AssetType.SourceRepository => "Repositori kode sumber",
        AssetType.WebApplication => "Aplikasi web",
        AssetType.Api => "API",
        AssetType.DependencyManifest => "Manifest dependensi",
        AssetType.DesktopArtifact => "Artefak aplikasi desktop",
        AssetType.Configuration => "Konfigurasi",
        _ => type.ToString(),
    };
}
