using System.Globalization;
using CyberNalar.Application.Reports;
using CyberNalar.Domain.Reports;
using SkiaSharp;

namespace CyberNalar.Infrastructure.Reports.Renderers;

/// <summary>
/// PDF A4 dengan SkiaSharp (backend PDF Skia, MIT; sudah dipakai Avalonia) dan fon Inter/JetBrains Mono (OFL)
/// yang disematkan (ADR-0023). Tata letak dua tahap: blok diukur dan dipecah ke halaman, lalu digambar sehingga
/// "Halaman x dari y" benar. Header tabel diulang di halaman berikutnya.
/// </summary>
public sealed class PdfReportRenderer : IReportRenderer
{
    private const float PageW = 595.28f;
    private const float PageH = 841.89f;
    private const float Margin = 56f;
    private const float Top = 70f;
    private const float Bottom = PageH - 64f;
    private const float Width = PageW - (2 * Margin);

    private static readonly SKColor Ink = SKColor.Parse("#111827");
    private static readonly SKColor Muted = SKColor.Parse("#4B5563");
    private static readonly SKColor Line = SKColor.Parse("#D1D5DB");
    private static readonly SKColor Brand = SKColor.Parse("#17A05D");
    private static readonly SKColor HeaderFill = SKColor.Parse("#F3F4F6");
    private static readonly SKColor CodeFill = SKColor.Parse("#F9FAFB");

    public ReportFormat Format => ReportFormat.Pdf;

    public byte[] Render(ReportDocument document, string contentSha256)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var fonts = new Fonts();
        var layout = new Layout(fonts);
        layout.Cover(document, contentSha256);
        foreach (var section in document.Sections.Where(s => s.Section != ReportSection.Cover))
        {
            layout.Section(section);
        }
        using var ms = new MemoryStream();
        var meta = new SKDocumentPdfMetadata
        {
            Title = document.Meta.Title,
            Subject = $"Security assessment report · {document.Meta.ProjectName}",
            Creator = $"CyberNalar {document.Meta.GeneratorVersion}",
            Producer = "CyberNalar (SkiaSharp PDF)",
            Author = document.Meta.PreparedBy ?? string.Empty,
            Creation = document.Meta.GeneratedAt.UtcDateTime,
            Modified = document.Meta.GeneratedAt.UtcDateTime,
            RasterDpi = 72,
        };
        using (var pdf = SKDocument.CreatePdf(ms, meta))
        {
            var total = layout.Pages.Count;
            for (var i = 0; i < total; i++)
            {
                var canvas = pdf.BeginPage(PageW, PageH);
                if (i > 0)
                {
                    DrawChrome(canvas, fonts, document, contentSha256, i + 1, total);
                }
                foreach (var op in layout.Pages[i])
                {
                    op(canvas);
                }
                pdf.EndPage();
            }
            pdf.Close();
        }
        return ms.ToArray();
    }

    private static void DrawChrome(SKCanvas canvas, Fonts fonts, ReportDocument doc, string sha, int page, int total)
    {
        using var paint = new SKPaint { Color = Muted, IsAntialias = true };
        using var rule = new SKPaint { Color = Line, StrokeWidth = 0.6f, IsAntialias = true };
        var f = fonts.Font(fonts.Regular, 7.5f);
        canvas.DrawText($"CyberNalar · {Fit(doc.Meta.Title, f, Width * 0.6f)}", Margin, 40, SKTextAlign.Left, f, paint);
        canvas.DrawText(Fit(doc.Meta.Classification, f, Width * 0.38f), PageW - Margin, 40, SKTextAlign.Right, f, paint);
        canvas.DrawLine(Margin, 48, PageW - Margin, 48, rule);
        canvas.DrawLine(Margin, PageH - 46, PageW - Margin, PageH - 46, rule);
        canvas.DrawText($"Version {doc.Meta.Version} · content SHA-256 {sha[..12]}…", Margin, PageH - 34, SKTextAlign.Left, f, paint);
        canvas.DrawText($"Page {page} of {total}", PageW - Margin, PageH - 34, SKTextAlign.Right, f, paint);
    }

    private static string Fit(string text, SKFont font, float max)
    {
        if (font.MeasureText(text) <= max)
        {
            return text;
        }
        var s = text;
        while (s.Length > 1 && font.MeasureText(s + "…") > max)
        {
            s = s[..^1];
        }
        return s + "…";
    }

    private sealed class Fonts : IDisposable
    {
        public SKTypeface Regular { get; } = Load("Fonts.Inter-Regular.ttf");
        public SKTypeface Medium { get; } = Load("Fonts.Inter-Medium.ttf");
        public SKTypeface Bold { get; } = Load("Fonts.Inter-SemiBold.ttf");
        public SKTypeface Mono { get; } = Load("Fonts.JetBrainsMono-Regular.ttf");

        private readonly List<SKFont> _cache = [];

        public SKFont Font(SKTypeface face, float size)
        {
            var f = new SKFont(face, size) { Subpixel = true, Edging = SKFontEdging.Antialias };
            _cache.Add(f);
            return f;
        }

        private static SKTypeface Load(string name)
        {
            using var data = SKData.CreateCopy(ReportAssets.Read(name));
            return SKTypeface.FromData(data) ?? throw new InvalidOperationException($"Font {name} cannot be loaded.");
        }

        public void Dispose()
        {
            foreach (var f in _cache)
            {
                f.Dispose();
            }
            Regular.Dispose();
            Medium.Dispose();
            Bold.Dispose();
            Mono.Dispose();
        }
    }

    /// <summary>Penata halaman: menyusun operasi gambar per halaman.</summary>
    private sealed class Layout(Fonts fonts)
    {
        public List<List<Action<SKCanvas>>> Pages { get; } = [];
        private float _y;

        private List<Action<SKCanvas>> Page => Pages[^1];

        private void NewPage()
        {
            Pages.Add([]);
            _y = Top;
        }

        private void Ensure(float height)
        {
            if (Pages.Count == 0 || _y + height > Bottom)
            {
                NewPage();
            }
        }

        public void Cover(ReportDocument doc, string sha)
        {
            NewPage();
            var logo = ReportAssets.Logo;
            Page.Add(c =>
            {
                using var image = SKImage.FromEncodedData(logo);
                var w = 210f;
                var h = w * image.Height / image.Width;
                c.DrawImage(image, SKRect.Create(Margin, 80, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            });
            _y = 220;
            Text("SECURITY ASSESSMENT REPORT", fonts.Font(fonts.Medium, 9), Brand, 0, 14);
            _y += 4;
            Text(doc.Meta.Title, fonts.Font(fonts.Bold, 24), Ink, 0, 30);
            _y += 8;
            Text(ReportCatalog.Label(doc.Meta.Template), fonts.Font(fonts.Regular, 11), Muted, 0, 16);
            _y += 18;
            var cover = doc.Sections.FirstOrDefault(s => s.Section == ReportSection.Cover);
            foreach (var block in cover?.Blocks ?? [])
            {
                Block(block);
            }
            _y += 12;
            Counts(doc.Counts);
            // Kaki sampul: klasifikasi dan hash isi beku.
            var f = fonts.Font(fonts.Regular, 7.5f);
            var y = PageH - 90;
            Page.Add(c =>
            {
                using var p = new SKPaint { Color = Muted, IsAntialias = true };
                c.DrawText(doc.Meta.Classification, Margin, y, SKTextAlign.Left, f, p);
                c.DrawText($"Frozen content SHA-256: {sha}", Margin, y + 12, SKTextAlign.Left, f, p);
                c.DrawText($"Generated with CyberNalar {doc.Meta.GeneratorVersion}. Finding statuses are decided by analysts; AI output is a hypothesis.", Margin, y + 24,
                    SKTextAlign.Left, f, p);
            });
        }

        private void Counts(ReportCounts counts)
        {
            Ensure(56);
            var y = _y;
            var boxes = new[] { ("Validated by a human", counts.Validated, Brand), ("Not verified", counts.Unverified, SKColor.Parse("#B45309")), ("Rejected by analyst", counts.Rejected, Muted) };
            var w = (Width - 16) / 3;
            var label = fonts.Font(fonts.Regular, 8);
            var value = fonts.Font(fonts.Bold, 18);
            for (var i = 0; i < boxes.Length; i++)
            {
                var (text, n, color) = boxes[i];
                var x = Margin + (i * (w + 8));
                Page.Add(c =>
                {
                    using var stroke = new SKPaint { Color = Line, Style = SKPaintStyle.Stroke, StrokeWidth = 0.8f, IsAntialias = true };
                    using var bar = new SKPaint { Color = color, IsAntialias = true };
                    using var ink = new SKPaint { Color = Ink, IsAntialias = true };
                    using var muted = new SKPaint { Color = Muted, IsAntialias = true };
                    c.DrawRoundRect(SKRect.Create(x, y, w, 50), 4, 4, stroke);
                    c.DrawRect(SKRect.Create(x, y + 6, 3, 38), bar);
                    c.DrawText(n.ToString(CultureInfo.InvariantCulture), x + 12, y + 26, SKTextAlign.Left, value, ink);
                    c.DrawText(text, x + 12, y + 42, SKTextAlign.Left, label, muted);
                });
            }
            _y += 60;
        }

        public void Section(ReportSectionContent section)
        {
            // Setiap bagian utama dimulai pada halaman baru bila sisa ruang kurang dari sepertiga halaman.
            if (Pages.Count == 1 || _y > Bottom - 220)
            {
                NewPage();
            }
            else
            {
                _y += 14;
            }
            var font = fonts.Font(fonts.Bold, 15);
            Ensure(40);
            Text($"{section.Number}. {section.Title}", font, Ink, 0, 20);
            var y = _y + 2;
            Page.Add(c =>
            {
                using var p = new SKPaint { Color = Brand, StrokeWidth = 1.2f, IsAntialias = true };
                c.DrawLine(Margin, y, Margin + 48, y, p);
            });
            _y += 12;
            foreach (var block in section.Blocks)
            {
                Block(block);
            }
        }

        private void Block(ReportBlock b)
        {
            switch (b.Kind)
            {
                case BlockKind.Heading:
                    var size = b.Level <= 2 ? 12f : 10.5f;
                    Ensure(size * 3.2f);
                    _y += b.Level <= 2 ? 8 : 4;
                    Paragraph(b.Text ?? string.Empty, fonts.Font(fonts.Bold, size), Ink, 0, size * 1.35f);
                    _y += 3;
                    break;
                case BlockKind.Paragraph:
                    Paragraph(b.Text ?? string.Empty, fonts.Font(fonts.Regular, 9.5f), Ink, 0, 13.5f);
                    _y += 6;
                    break;
                case BlockKind.Bullets:
                    foreach (var item in b.Items ?? [])
                    {
                        var f = fonts.Font(fonts.Regular, 9.5f);
                        Ensure(14);
                        var y = _y;
                        Page.Add(c =>
                        {
                            using var p = new SKPaint { Color = Brand, IsAntialias = true };
                            c.DrawText("•", Margin + 4, y + 10, SKTextAlign.Left, f, p);
                        });
                        Paragraph(item, f, Ink, 14, 13.5f);
                        _y += 3;
                    }
                    _y += 4;
                    break;
                case BlockKind.KeyValues:
                    Pairs(b.Pairs ?? []);
                    _y += 6;
                    break;
                case BlockKind.Table when b.Table is not null:
                    Table(b.Table);
                    _y += 8;
                    break;
                case BlockKind.Callout:
                    Callout(b.Tone ?? "info", b.Text ?? string.Empty);
                    _y += 8;
                    break;
                case BlockKind.Code:
                    Code(b.Text ?? string.Empty);
                    _y += 8;
                    break;
            }
        }

        private void Text(string text, SKFont font, SKColor color, float indent, float lineHeight)
        {
            Paragraph(text, font, color, indent, lineHeight);
        }

        private void Paragraph(string text, SKFont font, SKColor color, float indent, float lineHeight)
        {
            foreach (var line in Wrap(text, font, Width - indent))
            {
                Ensure(lineHeight);
                var y = _y + (lineHeight * 0.78f);
                var l = line;
                Page.Add(c =>
                {
                    using var p = new SKPaint { Color = color, IsAntialias = true };
                    c.DrawText(l, Margin + indent, y, SKTextAlign.Left, font, p);
                });
                _y += lineHeight;
            }
        }

        private void Pairs(IReadOnlyList<ReportPair> pairs)
        {
            var key = fonts.Font(fonts.Medium, 8.5f);
            var value = fonts.Font(fonts.Regular, 9f);
            var keyW = Width * 0.3f;
            foreach (var pair in pairs)
            {
                var keyLines = Wrap(pair.Key, key, keyW - 8);
                var valueLines = Wrap(pair.Value, value, Width - keyW);
                var lines = Math.Max(keyLines.Count, valueLines.Count);
                const float lh = 12.5f;
                if (lines * lh > Bottom - Top)
                {
                    valueLines = valueLines.Take((int)((Bottom - Top) / lh) - 1).Append("[…]").ToList();
                    lines = valueLines.Count;
                }
                Ensure((lines * lh) + 5);
                var y = _y;
                Page.Add(c =>
                {
                    using var muted = new SKPaint { Color = Muted, IsAntialias = true };
                    using var ink = new SKPaint { Color = Ink, IsAntialias = true };
                    using var rule = new SKPaint { Color = Line, StrokeWidth = 0.4f, IsAntialias = true };
                    for (var i = 0; i < keyLines.Count; i++)
                    {
                        c.DrawText(keyLines[i], Margin, y + 9.5f + (i * lh), SKTextAlign.Left, key, muted);
                    }
                    for (var i = 0; i < valueLines.Count; i++)
                    {
                        c.DrawText(valueLines[i], Margin + keyW, y + 9.5f + (i * lh), SKTextAlign.Left, value, ink);
                    }
                    c.DrawLine(Margin, y + (lines * lh) + 2.5f, PageW - Margin, y + (lines * lh) + 2.5f, rule);
                });
                _y += (lines * lh) + 5;
            }
        }

        private void Table(ReportTable table)
        {
            var head = fonts.Font(fonts.Medium, 7.8f);
            var cell = fonts.Font(fonts.Regular, 7.8f);
            const float lh = 10.5f;
            const float pad = 4f;
            var n = table.Columns.Count;
            var weights = table.Widths is { Count: > 0 } w && w.Count == n ? w.Select(x => (float)x).ToArray() : Enumerable.Repeat(1f / n, n).ToArray();
            var sum = weights.Sum();
            var widths = weights.Select(x => x / sum * Width).ToArray();
            var lefts = new float[n];
            for (var i = 1; i < n; i++)
            {
                lefts[i] = lefts[i - 1] + widths[i - 1];
            }
            var headLines = table.Columns.Select((col, i) => Wrap(col, head, widths[i] - (2 * pad))).ToList();
            var headH = (headLines.Max(l => l.Count) * lh) + (2 * pad);

            void Header()
            {
                Ensure(headH + lh + (2 * pad));
                var y = _y;
                Page.Add(c =>
                {
                    using var fill = new SKPaint { Color = HeaderFill };
                    using var ink = new SKPaint { Color = Ink, IsAntialias = true };
                    c.DrawRect(SKRect.Create(Margin, y, Width, headH), fill);
                    for (var i = 0; i < n; i++)
                    {
                        for (var j = 0; j < headLines[i].Count; j++)
                        {
                            c.DrawText(headLines[i][j], Margin + lefts[i] + pad, y + pad + 8 + (j * lh), SKTextAlign.Left, head, ink);
                        }
                    }
                });
                _y += headH;
            }

            Header();
            var maxLines = (int)((Bottom - Top - headH - (2 * pad)) / lh) - 1;
            foreach (var row in table.Rows)
            {
                var lines = Enumerable.Range(0, n).Select(i => Wrap(i < row.Count ? row[i] : string.Empty, cell, widths[i] - (2 * pad))).ToList();
                for (var i = 0; i < n; i++)
                {
                    if (lines[i].Count > maxLines)
                    {
                        lines[i] = lines[i].Take(maxLines - 1).Append("[…]").ToList();
                    }
                }
                var h = (lines.Max(l => Math.Max(1, l.Count)) * lh) + (2 * pad);
                if (_y + h > Bottom)
                {
                    NewPage();
                    Header();
                }
                var y = _y;
                Page.Add(c =>
                {
                    using var ink = new SKPaint { Color = Ink, IsAntialias = true };
                    using var rule = new SKPaint { Color = Line, StrokeWidth = 0.5f, IsAntialias = true };
                    for (var i = 0; i < n; i++)
                    {
                        for (var j = 0; j < lines[i].Count; j++)
                        {
                            c.DrawText(lines[i][j], Margin + lefts[i] + pad, y + pad + 8 + (j * lh), SKTextAlign.Left, cell, ink);
                        }
                    }
                    c.DrawLine(Margin, y + h, PageW - Margin, y + h, rule);
                });
                _y += h;
            }
        }

        private void Callout(string tone, string text)
        {
            var (label, fill, bar) = tone switch
            {
                "ai" => ("AI · hypothesis, not evidence", SKColor.Parse("#F5F0FF"), SKColor.Parse("#7C3AED")),
                "unverified" => ("Not verified by a human", SKColor.Parse("#FFF7E6"), SKColor.Parse("#B45309")),
                "warning" => ("Attention", SKColor.Parse("#FFF7E6"), SKColor.Parse("#B45309")),
                "validated" => ("Validated by a human", SKColor.Parse("#ECFDF3"), Brand),
                _ => ("Notes", SKColor.Parse("#EFF6FF"), SKColor.Parse("#2563EB")),
            };
            var labelFont = fonts.Font(fonts.Bold, 8f);
            var body = fonts.Font(fonts.Regular, 9f);
            const float lh = 12.5f;
            var lines = Wrap(text, body, Width - 24);
            var start = 0;
            var first = true;
            while (start < lines.Count)
            {
                Ensure(40);
                var room = (int)((Bottom - _y - 26) / lh);
                var take = Math.Max(1, Math.Min(room, lines.Count - start));
                var chunk = lines.Skip(start).Take(take).ToList();
                var h = 22 + (chunk.Count * lh);
                var y = _y;
                var showLabel = first;
                Page.Add(c =>
                {
                    using var f = new SKPaint { Color = fill };
                    using var b = new SKPaint { Color = bar };
                    using var l = new SKPaint { Color = bar, IsAntialias = true };
                    using var ink = new SKPaint { Color = Ink, IsAntialias = true };
                    c.DrawRect(SKRect.Create(Margin, y, Width, h), f);
                    c.DrawRect(SKRect.Create(Margin, y, 3, h), b);
                    c.DrawText(showLabel ? label : label + " (continued)", Margin + 12, y + 13, SKTextAlign.Left, labelFont, l);
                    for (var i = 0; i < chunk.Count; i++)
                    {
                        c.DrawText(chunk[i], Margin + 12, y + 26 + (i * lh), SKTextAlign.Left, body, ink);
                    }
                });
                _y += h + 2;
                start += take;
                first = false;
            }
        }

        private void Code(string text)
        {
            var mono = fonts.Font(fonts.Mono, 7.5f);
            const float lh = 10f;
            var lines = new List<string>();
            foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\t', ' ').Split('\n'))
            {
                lines.AddRange(WrapChars(raw, mono, Width - 16));
            }
            var start = 0;
            while (start < lines.Count)
            {
                Ensure(lh + 12);
                var room = (int)((Bottom - _y - 10) / lh);
                var take = Math.Max(1, Math.Min(room, lines.Count - start));
                var chunk = lines.Skip(start).Take(take).ToList();
                var h = 10 + (chunk.Count * lh);
                var y = _y;
                Page.Add(c =>
                {
                    using var f = new SKPaint { Color = CodeFill };
                    using var s = new SKPaint { Color = Line, Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f };
                    using var ink = new SKPaint { Color = Ink, IsAntialias = true };
                    c.DrawRect(SKRect.Create(Margin, y, Width, h), f);
                    c.DrawRect(SKRect.Create(Margin, y, Width, h), s);
                    for (var i = 0; i < chunk.Count; i++)
                    {
                        c.DrawText(chunk[i], Margin + 8, y + 12 + (i * lh), SKTextAlign.Left, mono, ink);
                    }
                });
                _y += h + 2;
                start += take;
            }
        }

        /// <summary>Pemenggalan per kata; kata yang lebih panjang dari baris dipenggal per karakter.</summary>
        private static List<string> Wrap(string text, SKFont font, float width)
        {
            var result = new List<string>();
            foreach (var paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                var line = string.Empty;
                foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (font.MeasureText(candidate) <= width)
                    {
                        line = candidate;
                        continue;
                    }
                    if (line.Length > 0)
                    {
                        result.Add(line);
                    }
                    if (font.MeasureText(word) <= width)
                    {
                        line = word;
                    }
                    else
                    {
                        var parts = WrapChars(word, font, width);
                        result.AddRange(parts.Take(parts.Count - 1));
                        line = parts[^1];
                    }
                }
                result.Add(line);
            }
            return result;
        }

        private static List<string> WrapChars(string text, SKFont font, float width)
        {
            var result = new List<string>();
            var rest = text;
            while (rest.Length > 0)
            {
                var count = (int)font.BreakText(rest, width);
                count = Math.Clamp(count, 1, rest.Length);
                result.Add(rest[..count]);
                rest = rest[count..];
            }
            if (result.Count == 0)
            {
                result.Add(string.Empty);
            }
            return result;
        }
    }
}
