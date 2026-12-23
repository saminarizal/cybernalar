using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using CyberNalar.Application.Reports;
using CyberNalar.Domain.Reports;

namespace CyberNalar.Infrastructure.Reports.Renderers;

/// <summary>Aset tertanam: logo resmi (tidak diubah, hanya diskalakan proporsional) dan fon OFL aplikasi.</summary>
internal static class ReportAssets
{
    private static readonly Assembly Self = typeof(ReportAssets).Assembly;

    public static byte[] Logo => Read("Brand.logo-horizontal-light.png");

    public static byte[] Read(string name)
    {
        using var s = Self.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Resource {name} is not in the assembly.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}

/// <summary>JSON terstruktur: isi beku apa adanya beserta hash-nya, untuk diolah alat lain.</summary>
public sealed class JsonReportRenderer : IReportRenderer
{
    private static readonly JsonSerializerOptions Indented = new(ReportService.Json) { WriteIndented = true };

    public ReportFormat Format => ReportFormat.Json;

    public byte[] Render(ReportDocument document, string contentSha256)
    {
        var envelope = new
        {
            format = "cybernalar-report",
            schemaVersion = document.SchemaVersion,
            contentSha256,
            notice = "Finding groups: validated = validated by a human; unverified = not yet validated (tool result); rejected = rejected by an analyst. AI output is marked [AI, not evidence].",
            document,
        };
        return JsonSerializer.SerializeToUtf8Bytes(envelope, Indented);
    }
}

/// <summary>
/// Tabel temuan CSV (RFC 4180, UTF-8 dengan BOM agar terbaca spreadsheet). Sel yang diawali = + - @ diberi awalan
/// apostrof untuk mencegah injeksi formula.
/// </summary>
public sealed class CsvReportRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Csv;

    private static readonly string[] Header =
    [
        "key", "title", "group", "validation_status", "tool_severity", "cwe", "location", "asset", "tool", "first_seen",
        "decision_reason", "decision_time", "evidence_count", "ai_hypothesis", "ai_model", "priority_rank", "priority_score",
        "remediation_status", "remediation_due",
    ];

    public byte[] Render(ReportDocument document, string contentSha256)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sb = new StringBuilder();
        Line(sb, Header);
        foreach (var f in document.Findings)
        {
            Line(sb,
            [
                f.Key, f.Title, f.GroupLabel, f.ValidationLabel, ReportBuilder.SeverityLabel(f.Severity), f.Cwe, f.Location, f.Asset, f.Tools,
                Time(f.FirstSeen), f.DecisionReason, f.DecidedAt is { } d ? Time(d) : null, f.EvidenceCount.ToString(CultureInfo.InvariantCulture),
                f.AiHypothesis, f.AiModel, f.PriorityRank?.ToString(CultureInfo.InvariantCulture), f.PriorityScore?.ToString("0.000", CultureInfo.InvariantCulture),
                f.RemediationStatus, f.RemediationDue?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ]);
        }
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        return [.. preamble, .. body];
    }

    private static void Line(StringBuilder sb, IReadOnlyList<string?> cells)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }
            sb.Append(Escape(cells[i]));
        }
        sb.Append("\r\n");
    }

    public static string Escape(string? value)
    {
        var v = value ?? string.Empty;
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            v = "'" + v;
        }
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
    }

    private static string Time(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
