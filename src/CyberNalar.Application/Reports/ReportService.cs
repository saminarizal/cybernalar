using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CyberNalar.Application.Abstractions;
using CyberNalar.Domain;
using CyberNalar.Domain.Reports;

namespace CyberNalar.Application.Reports;

public sealed record ReportPreview(ReportDocument Document, string ContentSha256);

public sealed record ReportExportResult(ReportExportView Export, string AbsolutePath);

/// <summary>
/// Laporan berversi (ADR-0023): pratinjau dibuat dari data terkini tanpa disimpan; "buat versi" membekukan isi
/// (JSON kanonik + SHA-256) dan butir temuannya; ekspor PDF/DOCX/JSON/CSV selalu dibuat dari isi beku sebuah versi
/// sehingga semua format sama isinya, dan setiap ekspor dicatat beserta hash berkasnya.
/// </summary>
public sealed class ReportService(
    IReportRepository reports,
    IReportDataSource source,
    IEnumerable<IReportRenderer> renderers,
    IReportFileStore files,
    IClock clock,
    IDataChangeNotifier changes)
{
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static string GeneratorVersion { get; } =
        typeof(ReportService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    private readonly Dictionary<ReportFormat, IReportRenderer> _renderers = renderers.ToDictionary(r => r.Format);

    public IReadOnlyList<ReportFormat> SupportedFormats => _renderers.Keys.Order().ToList();

    public Task<IReadOnlyList<ReportSummary>> ListAsync(string? projectId, CancellationToken cancellationToken = default) => reports.ListAsync(projectId, cancellationToken);

    public async Task<ReportSummary> CreateAsync(string projectId, ReportTemplate template, string title, string? assessmentId = null, CancellationToken cancellationToken = default)
    {
        if ((title?.Trim().Length ?? 0) < 3)
        {
            throw new DomainRuleException("The report title must be at least 3 characters.");
        }
        var id = Guid.CreateVersion7().ToString();
        await reports.CreateAsync(id, projectId, assessmentId, template, title!.Trim(), clock.UtcNow, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("report", projectId));
        return (await reports.GetAsync(id, cancellationToken).ConfigureAwait(false))!;
    }

    public Task<IReadOnlyList<ReportVersionView>> VersionsAsync(string reportId, CancellationToken cancellationToken = default) => reports.VersionsAsync(reportId, cancellationToken);

    public Task<IReadOnlyList<ReportExportView>> ExportsAsync(string reportId, CancellationToken cancellationToken = default) => reports.ExportsAsync(reportId, cancellationToken);

    /// <summary>Pratinjau dari data terkini; tidak disimpan.</summary>
    public async Task<ReportPreview> PreviewAsync(string reportId, ReportCustomization customization, CancellationToken cancellationToken = default)
    {
        var report = await GetReportAsync(reportId, cancellationToken).ConfigureAwait(false);
        var versions = await reports.VersionsAsync(reportId, cancellationToken).ConfigureAwait(false);
        var (document, _) = await BuildAsync(report, versions.Count + 1, customization, cancellationToken).ConfigureAwait(false);
        return new ReportPreview(document, Sha256(Serialize(document)));
    }

    /// <summary>Membekukan isi laporan sebagai versi baru.</summary>
    public async Task<ReportVersionView> GenerateVersionAsync(string reportId, ReportCustomization customization, CancellationToken cancellationToken = default)
    {
        var report = await GetReportAsync(reportId, cancellationToken).ConfigureAwait(false);
        var versions = await reports.VersionsAsync(reportId, cancellationToken).ConfigureAwait(false);
        var number = versions.Count == 0 ? 1 : versions.Max(v => v.VersionNo) + 1;
        var (document, builder) = await BuildAsync(report, number, customization, cancellationToken).ConfigureAwait(false);
        var content = Serialize(document);
        var id = Guid.CreateVersion7().ToString();
        await reports.AddVersionAsync(new NewReportVersion(id, reportId, number, JsonSerializer.Serialize(Normalize(customization), Json), content, Sha256(content),
            builder.Items(), document.Meta.GeneratedAt), report.ProjectId, cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("report", report.ProjectId));
        return (await reports.VersionsAsync(reportId, cancellationToken).ConfigureAwait(false)).First(v => v.Id == id);
    }

    /// <summary>Isi beku sebuah versi, untuk pratinjau versi tersimpan.</summary>
    public async Task<ReportPreview> GetVersionAsync(string versionId, CancellationToken cancellationToken = default)
    {
        var v = await reports.GetVersionAsync(versionId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Report version not found.");
        var document = JsonSerializer.Deserialize<ReportDocument>(v.ContentJson, Json) ?? throw new InvalidDataException("The report version content cannot be read.");
        if (Sha256(v.ContentJson) != v.Version.ContentSha256)
        {
            throw new InvalidDataException("The report version content hash does not match; the content may have been changed outside the app.");
        }
        return new ReportPreview(document, v.Version.ContentSha256);
    }

    public async Task<ReportExportResult> ExportAsync(string versionId, ReportFormat format, CancellationToken cancellationToken = default)
    {
        if (!_renderers.TryGetValue(format, out var renderer))
        {
            throw new DomainRuleException($"The {ReportCatalog.Label(format)} format is not supported yet.");
        }
        var v = await reports.GetVersionAsync(versionId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Report version not found.");
        var preview = await GetVersionAsync(versionId, cancellationToken).ConfigureAwait(false);
        var bytes = renderer.Render(preview.Document, preview.ContentSha256);
        var name = $"{Slug(preview.Document.Meta.Title)}-v{v.Version.VersionNo}{ReportCatalog.Extension(format)}";
        var path = await files.WriteAsync(v.Version.ReportId, v.Version.VersionNo, name, bytes, cancellationToken).ConfigureAwait(false);
        var id = Guid.CreateVersion7().ToString();
        var redaction = JsonSerializer.Serialize(new { options = v.Version.Customization.Redaction, applied = preview.Document.RedactionsApplied, evidence = v.Version.Customization.Evidence }, Json);
        await reports.AddExportAsync(new NewReportExport(id, versionId, v.ProjectId, format, path, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.LongLength, redaction, clock.UtcNow),
            cancellationToken).ConfigureAwait(false);
        changes.Publish(new DataChange("report", v.ProjectId));
        var export = (await reports.ExportsAsync(v.Version.ReportId, cancellationToken).ConfigureAwait(false)).First(e => e.Id == id);
        return new ReportExportResult(export, files.Resolve(path));
    }

    public string ResolveExport(string relativePath) => files.Resolve(relativePath);

    public static string Serialize(ReportDocument document) => JsonSerializer.Serialize(document, Json);

    public static string Sha256(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private async Task<ReportSummary> GetReportAsync(string reportId, CancellationToken ct) =>
        await reports.GetAsync(reportId, ct).ConfigureAwait(false) ?? throw new NotFoundException("Report not found.");

    private async Task<(ReportDocument, ReportBuilder)> BuildAsync(ReportSummary report, int version, ReportCustomization customization, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(customization);
        var custom = Normalize(customization);
        if (custom.Title.Trim().Length < 3)
        {
            throw new DomainRuleException("The report title must be at least 3 characters.");
        }
        var data = await source.LoadAsync(report.ProjectId, custom.AssessmentId, ct).ConfigureAwait(false);
        var builder = new ReportBuilder(data, custom);
        // Waktu dipotong ke milidetik agar sama dengan yang tersimpan di basis data.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(clock.UtcNow.ToUnixTimeMilliseconds());
        return (builder.Build(report.Id, version, report.Template, now, GeneratorVersion), builder);
    }

    private static ReportCustomization Normalize(ReportCustomization c) => c with
    {
        Sections = ReportCatalog.Normalize(c.Sections),
        Redaction = c.Redaction with
        {
            MaxExcerptLines = Math.Clamp(c.Redaction.MaxExcerptLines, 5, 200),
            MaxExcerptChars = Math.Clamp(c.Redaction.MaxExcerptChars, 200, 20000),
        },
    };

    public static string Slug(string title)
    {
        var sb = new StringBuilder();
        foreach (var ch in title.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if ((ch == ' ' || ch == '-' || ch == '_') && sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }
        var s = sb.ToString().Trim('-');
        return s.Length == 0 ? "report" : s[..Math.Min(s.Length, 60)];
    }
}
