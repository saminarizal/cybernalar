using System.Text.RegularExpressions;

namespace CyberNalar.Domain.Reports;

/// <summary>Pilihan redaksi ekspor. Rahasia dan path lokal mesin analis selalu disamarkan.</summary>
public sealed record RedactionOptions(
    bool RedactEmails = true,
    bool RedactInternalHosts = false,
    bool IncludeCodeSnippets = true,
    int MaxExcerptLines = 30,
    int MaxExcerptChars = 2000)
{
    public static RedactionOptions Default { get; } = new();
}

public sealed record RedactedText(string Text, IReadOnlySet<string> Applied);

/// <summary>
/// Membuang informasi sensitif yang tidak diperlukan dari isi laporan (ADR-0023): kunci privat, nilai rahasia,
/// token mirip kunci, kredensial di URL dan string koneksi, path absolut mesin analis, serta (opsional) email dan
/// host internal. Pola mengikuti redaksi engine (app/ai/privacy.py) dengan tambahan untuk laporan.
/// </summary>
public sealed partial class ReportRedactor(RedactionOptions options, IReadOnlyCollection<string>? localRoots = null)
{
    private readonly string[] _roots = (localRoots ?? [])
        .Where(r => !string.IsNullOrWhiteSpace(r) && r.Length > 3)
        .Select(r => r.TrimEnd('/', '\\'))
        .Distinct(StringComparer.Ordinal)
        .OrderByDescending(r => r.Length)
        .ToArray();

    public RedactionOptions Options { get; } = options;

    public RedactedText Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new RedactedText(text ?? string.Empty, new HashSet<string>());
        }
        var applied = new HashSet<string>(StringComparer.Ordinal);
        var s = text;
        s = Replace(Pem(), s, "[KUNCI PRIVAT DISAMARKAN]", "secrets", applied);
        s = SecretAssign().Replace(s, m =>
        {
            applied.Add("secrets");
            return m.Groups["key"].Value + m.Groups["sep"].Value + m.Groups["q"].Value + "***" + m.Groups["q"].Value;
        });
        s = UrlCredential().Replace(s, m =>
        {
            applied.Add("secrets");
            return m.Groups["scheme"].Value + m.Groups["user"].Value + ":***@";
        });
        s = ConnectionPassword().Replace(s, m =>
        {
            applied.Add("secrets");
            return m.Groups["key"].Value + "=***";
        });
        s = Replace(KeyLike(), s, "***", "secrets", applied);
        s = Replace(Jwt(), s, "[JWT DISAMARKAN]", "secrets", applied);
        s = BearerToken().Replace(s, m =>
        {
            applied.Add("secrets");
            return m.Groups["p"].Value + "***";
        });
        foreach (var root in _roots)
        {
            if (s.Contains(root, StringComparison.Ordinal))
            {
                s = s.Replace(root, "[lokal]", StringComparison.Ordinal);
                applied.Add("local_paths");
            }
        }
        s = Replace(HomePath(), s, "[lokal]", "local_paths", applied);
        if (Options.RedactEmails)
        {
            s = Replace(Email(), s, "[email]", "emails", applied);
        }
        if (Options.RedactInternalHosts)
        {
            s = Replace(InternalHost(), s, "[host-internal]", "internal_hosts", applied);
        }
        return new RedactedText(s, applied);
    }

    /// <summary>Potongan bukti: diredaksi lalu dibatasi jumlah baris/karakternya.</summary>
    public RedactedText Excerpt(string? text, bool isCode)
    {
        if (isCode && !Options.IncludeCodeSnippets)
        {
            return new RedactedText("[potongan kode tidak disertakan sesuai pengaturan redaksi]", new HashSet<string> { "code_removed" });
        }
        var r = Redact(text);
        var lines = r.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var applied = new HashSet<string>(r.Applied, StringComparer.Ordinal);
        var cut = string.Join('\n', lines.Take(Options.MaxExcerptLines));
        if (lines.Length > Options.MaxExcerptLines)
        {
            applied.Add("truncated");
        }
        if (cut.Length > Options.MaxExcerptChars)
        {
            cut = cut[..Options.MaxExcerptChars];
            applied.Add("truncated");
        }
        if (applied.Contains("truncated"))
        {
            cut += "\n[… dipotong]";
        }
        return new RedactedText(cut, applied);
    }

    private static string Replace(Regex regex, string input, string replacement, string tag, HashSet<string> applied)
    {
        var output = regex.Replace(input, replacement);
        if (!ReferenceEquals(output, input) && output != input)
        {
            applied.Add(tag);
        }
        return output;
    }

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----", RegexOptions.Singleline)]
    private static partial Regex Pem();

    [GeneratedRegex(@"(?<key>\b(?:pass(?:word|wd)?|pwd|secret|token|api[_-]?key|access[_-]?key|private[_-]?key|client[_-]?secret|auth|credential)s?\b)(?<sep>\s*[:=]\s*|\s*\(\s*)(?<q>['""])(?<v>[^'""\n]{3,})\k<q>", RegexOptions.IgnoreCase)]
    private static partial Regex SecretAssign();

    [GeneratedRegex(@"(?<scheme>\b[a-z][a-z0-9+.-]*://)(?<user>[^:/@\s]+):[^@/\s]+@", RegexOptions.IgnoreCase)]
    private static partial Regex UrlCredential();

    [GeneratedRegex(@"(?<key>\b(?:Password|Pwd)\s*)=[^;'""\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex ConnectionPassword();

    [GeneratedRegex(@"\b(?:AKIA[0-9A-Z]{16}|gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{22,}|sk-[A-Za-z0-9_-]{20,}|xox[abprs]-[A-Za-z0-9-]{10,}|AIza[0-9A-Za-z_-]{35})\b")]
    private static partial Regex KeyLike();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"(?<p>\bBearer\s+)[A-Za-z0-9._~+/=-]{16,}", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"(?<![\w.])(?:/(?:home|Users|root)/[^\s'""/]+|[A-Za-z]:\\Users\\[^\s'""\\]+)")]
    private static partial Regex HomePath();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b")]
    private static partial Regex Email();

    [GeneratedRegex(@"\b(?:[a-z0-9-]+\.)+(?:internal|corp|local|lan|intra)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InternalHost();
}
