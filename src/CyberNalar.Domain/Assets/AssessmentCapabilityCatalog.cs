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
public sealed record AssessmentCapability(AssessmentType Type, IReadOnlyList<string> InputFormats, ImporterStatus Status, string Note);

/// <summary>
/// Katalog kemampuan asesmen per jenis aset. CyberNalar tidak memindai; kemampuan berarti hasil alat
/// pihak ketiga yang dapat diimpor untuk aset tersebut (ADR-0002, docs/04).
/// </summary>
public static class AssessmentCapabilityCatalog
{
    private static readonly string[] Sarif = ["SARIF 2.1.0"];
    private static readonly string[] Sca = ["Trivy JSON", "OSV-Scanner JSON"];
    private static readonly string[] Zap = ["OWASP ZAP JSON"];

    public static IReadOnlyList<AssessmentCapability> For(AssetType type) => type switch
    {
        AssetType.SourceRepository =>
        [
            new(AssessmentType.Sast, Sarif, ImporterStatus.Planned, "Hasil Semgrep, CodeQL, atau alat SAST lain yang mengekspor SARIF."),
            new(AssessmentType.Sca, Sca, ImporterStatus.Planned, "Dependensi yang dideklarasikan di repositori."),
            new(AssessmentType.Configuration, Sarif, ImporterStatus.Planned, "Pemeriksa konfigurasi dan IaC yang mengekspor SARIF."),
        ],
        AssetType.WebApplication =>
        [
            new(AssessmentType.Dast, Zap, ImporterStatus.Planned, "Laporan pemindaian ZAP yang Anda jalankan sendiri pada aplikasi berizin."),
        ],
        AssetType.Api =>
        [
            new(AssessmentType.Dast, Zap, ImporterStatus.Planned, "Laporan ZAP API scan (OpenAPI atau GraphQL)."),
            new(AssessmentType.Sast, Sarif, ImporterStatus.Planned, "Bila kode sumber API ikut diases."),
        ],
        AssetType.DependencyManifest =>
        [
            new(AssessmentType.Sca, Sca, ImporterStatus.Planned, "Manifest seperti requirements.txt, package-lock.json, atau SBOM."),
        ],
        AssetType.DesktopArtifact =>
        [
            new(AssessmentType.DesktopArtifact, Sarif, ImporterStatus.Planned, "Analisis biner atau paket installer yang mengekspor SARIF."),
            new(AssessmentType.Sca, Sca, ImporterStatus.Planned, "Komponen pihak ketiga dari SBOM artefak."),
        ],
        AssetType.Configuration =>
        [
            new(AssessmentType.Configuration, Sarif, ImporterStatus.Planned, "Berkas konfigurasi server, kontainer, atau cloud."),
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
