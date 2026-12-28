namespace CyberNalar.Domain.Imports;

/// <summary>Satu format laporan yang importernya tersedia di engine (sumber: engines/security/app/importers/registry.py).</summary>
public sealed record ImportFormat(string Id, string Label, string Tool);

/// <summary>
/// Satu-satunya daftar format impor di sisi .NET: dipakai validasi <c>ImportService</c>, label hasil impor,
/// pilihan format di layar Import, dan katalog kemampuan aset. Harus sama dengan registri engine
/// (dicek oleh <c>ImportFormatCatalogTests</c> terhadap skema kontrak IPC).
/// </summary>
public static class ImportFormats
{
    public const string Auto = "auto";

    public static IReadOnlyList<ImportFormat> All { get; } =
    [
        new("sarif-2.1.0", "SARIF 2.1.0", "SARIF tools"),
        new("semgrep-json", "Semgrep JSON", "Semgrep / Opengrep"),
        new("bandit-json", "Bandit JSON", "Bandit"),
        new("trivy-json", "Trivy JSON", "Trivy"),
        new("osv-json", "OSV-Scanner JSON", "OSV-Scanner"),
        new("zap-json", "ZAP traditional-json", "ZAP"),
        new("gitleaks-json", "Gitleaks JSON", "Gitleaks"),
        new("grype-json", "Grype JSON", "Grype"),
        new("pip-audit-json", "pip-audit JSON", "pip-audit"),
        new("npm-audit-json", "npm audit JSON (v2)", "npm audit"),
        new("kics-json", "KICS JSON", "KICS"),
        new("hadolint-json", "Hadolint JSON", "Hadolint"),
        new("modelscan-json", "ModelScan JSON", "ModelScan"),
        new("modelaudit-json", "ModelAudit JSON", "ModelAudit"),
        new("nuclei-jsonl", "Nuclei JSONL", "Nuclei"),
        new("promptfoo-json", "promptfoo JSON", "promptfoo"),
        new("cyclonedx-json", "CycloneDX JSON (SBOM/VDR/VEX)", "CycloneDX"),
        new("garak-hitlog", "garak hitlog (JSONL)", "garak"),
        new("burp-xml", "Burp Suite XML", "Burp Suite"),
        new("nessus-xml", "Nessus (.nessus)", "Nessus"),
        new("openvas-xml", "OpenVAS XML", "OpenVAS"),
        new("dependency-check-json", "Dependency-Check JSON", "OWASP Dependency-Check"),
        new("resilience-json", "Resilience JSON", "CyberNalar resilience tester"),
    ];

    public static bool IsAccepted(string id) => id == Auto || All.Any(f => f.Id == id);

    public static string Label(string id) => All.FirstOrDefault(f => f.Id == id)?.Label ?? "Unknown";

    /// <summary>Daftar singkat untuk teks bantuan di layar Import.</summary>
    public static string Summary => string.Join(" · ", All.Select(f => f.Label));
}
