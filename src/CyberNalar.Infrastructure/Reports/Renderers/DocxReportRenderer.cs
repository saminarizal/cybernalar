using System.Globalization;
using CyberNalar.Application.Reports;
using CyberNalar.Domain.Reports;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace CyberNalar.Infrastructure.Reports.Renderers;

/// <summary>
/// DOCX dengan DocumentFormat.OpenXml (MIT). Memakai gaya Word bawaan (Title, Heading1–3) sehingga daftar isi dan
/// navigasi Word berfungsi; logo resmi disisipkan apa adanya dengan rasio aslinya. Header memuat klasifikasi,
/// footer memuat nomor halaman dan hash isi.
/// </summary>
public sealed class DocxReportRenderer : IReportRenderer
{
    private const string FontName = "Calibri";
    private const string MonoName = "Consolas";

    public ReportFormat Format => ReportFormat.Docx;

    public byte[] Render(ReportDocument document, string contentSha256)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            doc.PackageProperties.Title = document.Meta.Title;
            doc.PackageProperties.Creator = document.Meta.PreparedBy ?? "CyberNalar";
            doc.PackageProperties.Subject = $"Security assessment report · {document.Meta.ProjectName}";
            doc.PackageProperties.Created = document.Meta.GeneratedAt.UtcDateTime;
            doc.PackageProperties.Modified = document.Meta.GeneratedAt.UtcDateTime;
            var main = doc.AddMainDocumentPart();
            AddStyles(main);
            var body = new Body();
            main.Document = new Document(body);

            Cover(main, body, document, contentSha256);
            foreach (var section in document.Sections.Where(s => s.Section != ReportSection.Cover))
            {
                body.Append(Para($"{section.Number}. {section.Title}", "Heading1"));
                foreach (var block in section.Blocks)
                {
                    Block(body, block);
                }
            }

            var header = main.AddNewPart<HeaderPart>();
            header.Header = new Header(Para($"CyberNalar · {document.Meta.Title} · {document.Meta.Classification}", "Small"));
            var footer = main.AddNewPart<FooterPart>();
            footer.Footer = new Footer(new Paragraph(
                new ParagraphProperties(new ParagraphStyleId { Val = "Small" }),
                MakeRun($"Version {document.Meta.Version} · content SHA-256 {contentSha256[..12]}… · Page "),
                new Run(new FieldChar { FieldCharType = FieldCharValues.Begin }),
                new Run(new FieldCode(" PAGE ") { Space = SpaceProcessingModeValues.Preserve }),
                new Run(new FieldChar { FieldCharType = FieldCharValues.End }),
                MakeRun(" of "),
                new Run(new FieldChar { FieldCharType = FieldCharValues.Begin }),
                new Run(new FieldCode(" NUMPAGES ") { Space = SpaceProcessingModeValues.Preserve }),
                new Run(new FieldChar { FieldCharType = FieldCharValues.End })));
            body.Append(new SectionProperties(
                new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(header) },
                new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(footer) },
                new TitlePage(),
                new PageSize { Width = 11906U, Height = 16838U },
                new PageMargin { Top = 1134, Bottom = 1134, Left = 1134U, Right = 1134U, Header = 567U, Footer = 567U }));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private static void Cover(MainDocumentPart main, Body body, ReportDocument document, string sha)
    {
        var image = main.AddImagePart(ImagePartType.Png);
        var logo = ReportAssets.Logo;
        using (var s = new MemoryStream(logo))
        {
            image.FeedData(s);
        }
        var (pxW, pxH) = PngSize(logo);
        const long widthEmu = 2_700_000L; // ±7,5 cm
        var heightEmu = widthEmu * pxH / pxW;
        body.Append(new Paragraph(new Run(Picture(main.GetIdOfPart(image), widthEmu, heightEmu))));
        body.Append(Para(string.Empty));
        body.Append(Para("SECURITY ASSESSMENT REPORT", "Eyebrow"));
        body.Append(Para(document.Meta.Title, "Title"));
        body.Append(Para(ReportCatalog.Label(document.Meta.Template), "Subtitle"));
        var cover = document.Sections.FirstOrDefault(s => s.Section == ReportSection.Cover);
        foreach (var block in cover?.Blocks ?? [])
        {
            Block(body, block);
        }
        var c = document.Counts;
        body.Append(MakeTable(new ReportTable(["Validated by a human", "Not verified", "Rejected by analyst"],
            [[c.Validated.ToString(CultureInfo.InvariantCulture), c.Unverified.ToString(CultureInfo.InvariantCulture), c.Rejected.ToString(CultureInfo.InvariantCulture)]])));
        body.Append(Para(string.Empty));
        body.Append(Para($"{document.Meta.Classification}. Frozen content SHA-256: {sha}", "Small"));
        body.Append(Para($"Generated with CyberNalar {document.Meta.GeneratorVersion}. Finding statuses are decided by analysts; AI output is a hypothesis.", "Small"));
        body.Append(new Paragraph(new Run(new Break { Type = BreakValues.Page })));
    }

    private static void Block(Body body, ReportBlock b)
    {
        switch (b.Kind)
        {
            case BlockKind.Heading:
                body.Append(Para(b.Text ?? string.Empty, b.Level <= 2 ? "Heading2" : "Heading3"));
                break;
            case BlockKind.Paragraph:
                body.Append(Para(b.Text ?? string.Empty));
                break;
            case BlockKind.Bullets:
                foreach (var item in b.Items ?? [])
                {
                    body.Append(Para("• " + item, "ListLike"));
                }
                break;
            case BlockKind.KeyValues:
                body.Append(MakeTable(new ReportTable(["Item", "Value"], (b.Pairs ?? []).Select(p => (IReadOnlyList<string>)[p.Key, p.Value]).ToList(), [0.3, 0.7]), header: false));
                body.Append(Para(string.Empty, "Spacer"));
                break;
            case BlockKind.Table when b.Table is not null:
                body.Append(MakeTable(b.Table));
                body.Append(Para(string.Empty, "Spacer"));
                break;
            case BlockKind.Callout:
                var label = b.Tone switch
                {
                    "ai" => "AI · hypothesis, not evidence",
                    "unverified" => "Not verified by a human",
                    "warning" => "Attention",
                    "validated" => "Validated by a human",
                    _ => "Notes",
                };
                var style = b.Tone switch { "ai" => "CalloutAi", "unverified" or "warning" => "CalloutWarn", _ => "CalloutInfo" };
                body.Append(new Paragraph(new ParagraphProperties(new ParagraphStyleId { Val = style }),
                    new Run(new RunProperties(new Bold()), new Text(label + ": ") { Space = SpaceProcessingModeValues.Preserve }),
                    MakeRun(b.Text ?? string.Empty)));
                break;
            case BlockKind.Code:
                foreach (var line in (b.Text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                {
                    body.Append(Para(line, "Code"));
                }
                break;
        }
    }

    private static Table MakeTable(ReportTable t, bool header = true)
    {
        var total = 9638; // lebar isi A4 dengan margin 2 cm, dalam twip
        var weights = t.Widths is { Count: > 0 } w && w.Count == t.Columns.Count ? w : Enumerable.Repeat(1.0 / t.Columns.Count, t.Columns.Count).ToList();
        var sum = weights.Sum();
        var widths = weights.Select(x => (int)(x / sum * total)).ToList();
        var table = new Table(new TableProperties(
            new TableStyle { Val = "TableGrid" },
            new TableWidth { Width = total.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa },
            new TableLayout { Type = TableLayoutValues.Fixed },
            new TableBorders(
                new TopBorder { Val = BorderValues.Single, Size = 4, Color = "D1D5DB" },
                new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "D1D5DB" },
                new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "D1D5DB" },
                new RightBorder { Val = BorderValues.Single, Size = 4, Color = "D1D5DB" },
                new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "D1D5DB" },
                new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "D1D5DB" })));
        table.Append(new TableGrid(widths.Select(x => new GridColumn { Width = x.ToString(CultureInfo.InvariantCulture) })));
        if (header)
        {
            var hr = new TableRow(new TableRowProperties(new TableHeader()));
            for (var i = 0; i < t.Columns.Count; i++)
            {
                hr.Append(Cell(t.Columns[i], widths[i], shaded: true, bold: true));
            }
            table.Append(hr);
        }
        foreach (var row in t.Rows)
        {
            var tr = new TableRow(new TableRowProperties(new CantSplit()));
            for (var i = 0; i < t.Columns.Count; i++)
            {
                tr.Append(Cell(i < row.Count ? row[i] : string.Empty, widths[i], shaded: false, bold: !header && i == 0));
            }
            table.Append(tr);
        }
        return table;
    }

    private static TableCell Cell(string text, int width, bool shaded, bool bold)
    {
        var props = new TableCellProperties(new TableCellWidth { Width = width.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa });
        if (shaded)
        {
            props.Append(new Shading { Val = ShadingPatternValues.Clear, Fill = "F3F4F6", Color = "auto" });
        }
        var cell = new TableCell(props);
        foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var run = MakeRun(line);
            if (bold)
            {
                run.RunProperties = new RunProperties(new Bold());
            }
            cell.Append(new Paragraph(new ParagraphProperties(new ParagraphStyleId { Val = "TableText" }), run));
        }
        return cell;
    }

    private static Paragraph Para(string text, string? style = null)
    {
        var p = new Paragraph();
        if (style is not null)
        {
            p.Append(new ParagraphProperties(new ParagraphStyleId { Val = style }));
        }
        p.Append(MakeRun(text));
        return p;
    }

    private static Run MakeRun(string text) => new(new Text(Sanitize(text)) { Space = SpaceProcessingModeValues.Preserve });

    /// <summary>Karakter kontrol tidak sah di XML dibuang agar dokumen tetap valid.</summary>
    private static string Sanitize(string s) => new(s.Where(ch => ch is '\t' or '\n' or '\r' || !char.IsControl(ch)).ToArray());

    private static void AddStyles(MainDocumentPart main)
    {
        var styles = main.AddNewPart<StyleDefinitionsPart>();
        styles.Styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(new RunFonts { Ascii = FontName, HighAnsi = FontName, ComplexScript = FontName },
                    new FontSize { Val = "20" }, new Languages { Val = "en-US" })),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "100", Line = "276", LineRule = LineSpacingRuleValues.Auto }))),
            MakeStyle("Normal", "Normal", null, null, isDefault: true),
            MakeStyle("Title", "Title", "36", "111827", bold: true, after: "120"),
            MakeStyle("Subtitle", "Subtitle", "22", "4B5563", after: "240"),
            MakeStyle("Eyebrow", "Eyebrow", "18", "17A05D", bold: true, after: "60"),
            MakeStyle("Heading1", "heading 1", "30", "111827", bold: true, before: "360", after: "160", outline: 0, border: "17A05D"),
            MakeStyle("Heading2", "heading 2", "24", "111827", bold: true, before: "240", after: "100", outline: 1),
            MakeStyle("Heading3", "heading 3", "21", "111827", bold: true, before: "160", after: "80", outline: 2),
            MakeStyle("Small", "Small", "16", "4B5563", after: "40"),
            MakeStyle("TableText", "Table Text", "16", null, after: "0"),
            MakeStyle("ListLike", "List Like", null, null, after: "60", indent: "284"),
            MakeStyle("Spacer", "Spacer", "8", null, after: "0"),
            MakeStyle("Code", "Code", "15", "111827", after: "0", font: MonoName, fill: "F9FAFB"),
            MakeStyle("CalloutAi", "Callout AI", "19", "111827", after: "160", fill: "F5F0FF", border: "7C3AED", leftBorder: true),
            MakeStyle("CalloutWarn", "Callout Warning", "19", "111827", after: "160", fill: "FFF7E6", border: "B45309", leftBorder: true),
            MakeStyle("CalloutInfo", "Callout Info", "19", "111827", after: "160", fill: "EFF6FF", border: "2563EB", leftBorder: true),
            new Style(new StyleName { Val = "Table Grid" }, new BasedOn { Val = "TableNormal" }) { Type = StyleValues.Table, StyleId = "TableGrid" });
    }

    private static Style MakeStyle(string id, string name, string? size, string? color, bool bold = false, string? before = null, string? after = null, int? outline = null,
        bool pageBreak = false, string? border = null, bool leftBorder = false, string? indent = null, string? font = null, string? fill = null, bool isDefault = false)
    {
        var ppr = new StyleParagraphProperties();
        if (pageBreak)
        {
            ppr.Append(new PageBreakBefore());
        }
        if (border is not null)
        {
            ppr.Append(leftBorder
                ? new ParagraphBorders(new LeftBorder { Val = BorderValues.Single, Size = 18, Space = 8, Color = border })
                : new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 6, Space = 4, Color = border }));
        }
        if (fill is not null)
        {
            ppr.Append(new Shading { Val = ShadingPatternValues.Clear, Fill = fill, Color = "auto" });
        }
        if (before is not null || after is not null)
        {
            ppr.Append(new SpacingBetweenLines { Before = before, After = after });
        }
        if (indent is not null)
        {
            ppr.Append(new Indentation { Left = indent, Hanging = "142" });
        }
        if (outline is { } o)
        {
            ppr.Append(new OutlineLevel { Val = o });
        }
        var rpr = new StyleRunProperties();
        if (font is not null)
        {
            rpr.Append(new RunFonts { Ascii = font, HighAnsi = font, ComplexScript = font });
        }
        if (bold)
        {
            rpr.Append(new Bold());
        }
        if (color is not null)
        {
            rpr.Append(new Color { Val = color });
        }
        if (size is not null)
        {
            rpr.Append(new FontSize { Val = size });
        }
        var style = new Style(new StyleName { Val = name }, new PrimaryStyle()) { Type = StyleValues.Paragraph, StyleId = id };
        if (isDefault)
        {
            style.Default = true;
        }
        if (!isDefault)
        {
            style.Append(new BasedOn { Val = "Normal" }, new NextParagraphStyle { Val = "Normal" });
        }
        style.Append(ppr, rpr);
        return style;
    }

    private static Drawing Picture(string relationshipId, long cx, long cy) => new(
        new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
            new DW.DocProperties { Id = 1U, Name = "Logo CyberNalar", Description = "Official CyberNalar logo" },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(
                new PIC.Picture(
                    new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = 0U, Name = "logo.png" }, new PIC.NonVisualPictureDrawingProperties()),
                    new PIC.BlipFill(new A.Blip { Embed = relationshipId }, new A.Stretch(new A.FillRectangle())),
                    new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0L, Y = 0L }, new A.Extents { Cx = cx, Cy = cy }),
                        new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U });

    /// <summary>Ukuran PNG dari header IHDR (tanpa dependensi gambar).</summary>
    private static (long Width, long Height) PngSize(byte[] png) =>
        (((long)png[16] << 24) | ((long)png[17] << 16) | ((long)png[18] << 8) | png[19],
         ((long)png[20] << 24) | ((long)png[21] << 16) | ((long)png[22] << 8) | png[23]);
}
