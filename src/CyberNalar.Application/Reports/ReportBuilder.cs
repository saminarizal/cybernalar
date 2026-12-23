using System.Globalization;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Remediation;
using CyberNalar.Domain.Reports;

namespace CyberNalar.Application.Reports;

/// <summary>
/// Menyusun isi laporan beku dari data sumber (ADR-0023). Fungsi murni: tidak membaca basis data atau jam. Aturan:
/// temuan dikelompokkan menurut keputusan manusia (tervalidasi / belum diverifikasi / ditolak) dan kelompok itu
/// selalu terlihat; keluaran AI selalu bertanda "AI, bukan bukti"; semua teks bebas melewati redaksi.
/// </summary>
public sealed class ReportBuilder
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly ReportSourceData _data;
    private readonly ReportCustomization _custom;
    private readonly ReportRedactor _redactor;
    private readonly HashSet<string> _applied = new(StringComparer.Ordinal);
    private readonly List<ReportFinding> _included;
    private readonly Dictionary<string, ReportRemediation> _remediationByFinding;

    public ReportBuilder(ReportSourceData data, ReportCustomization customization)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(customization);
        _data = data;
        _custom = customization;
        _redactor = new ReportRedactor(customization.Redaction, data.LocalRoots);
        var selected = customization.FindingIds is { } ids ? ids.ToHashSet(StringComparer.Ordinal) : null;
        _included = data.Findings
            .Where(f => selected is null || selected.Contains(f.Id))
            .Where(f => Group(f.Validation) switch
            {
                ReportFindingGroup.Unverified => customization.IncludeUnverified,
                ReportFindingGroup.Rejected => customization.IncludeRejected,
                _ => true,
            })
            .OrderBy(f => Group(f.Validation))
            .ThenBy(f => data.Ranking?.ByFinding.GetValueOrDefault(f.Id)?.Rank ?? int.MaxValue)
            .ThenBy(f => f.Severity)
            .ThenBy(f => f.Key, StringComparer.Ordinal)
            .ToList();
        _remediationByFinding = new Dictionary<string, ReportRemediation>(StringComparer.Ordinal);
        foreach (var task in data.Remediation.OrderBy(t => RemediationWorkflow.IsClosed(t.Status)))
        {
            foreach (var f in task.FindingIds)
            {
                _remediationByFinding.TryAdd(f, task);
            }
        }
    }

    public IReadOnlyList<ReportFinding> Included => _included;

    public static ReportFindingGroup Group(ValidationStatus status) => status switch
    {
        ValidationStatus.Confirmed or ValidationStatus.RiskAccepted or ValidationStatus.FixedVerified => ReportFindingGroup.Validated,
        ValidationStatus.FalsePositive or ValidationStatus.Duplicate or ValidationStatus.NotApplicable => ReportFindingGroup.Rejected,
        _ => ReportFindingGroup.Unverified,
    };

    public ReportDocument Build(string reportId, int version, ReportTemplate template, DateTimeOffset generatedAt, string generatorVersion)
    {
        var assessment = _custom.AssessmentId is { } aid ? _data.Assessments.FirstOrDefault(a => a.Id == aid) : null;
        var scopeAssessments = assessment is null ? _data.Assessments : [assessment];
        DateOnly? start = scopeAssessments.Count == 0 ? null : DateOnly.FromDateTime(scopeAssessments.Min(a => a.CreatedAt).UtcDateTime);
        DateOnly? end = scopeAssessments.Count == 0 ? null : DateOnly.FromDateTime(scopeAssessments.Max(a => a.ClosedAt ?? generatedAt).UtcDateTime);
        var meta = new ReportMeta(reportId, version, template, Clean(_custom.Title)!, _data.Project.Name, _data.Project.AssetOwner,
            Clean(_custom.Organization), Clean(_custom.PreparedBy), _custom.Classification, assessment?.Name, start, end, generatedAt, generatorVersion);

        var sections = new List<ReportSectionContent>();
        var number = 0;
        foreach (var section in ReportCatalog.Normalize(_custom.Sections))
        {
            var blocks = section switch
            {
                ReportSection.Cover => Cover(meta),
                ReportSection.ExecutiveSummary => ExecutiveSummary(),
                ReportSection.Objectives => Objectives(scopeAssessments),
                ReportSection.AuthorizedScope => Scope(),
                ReportSection.Methodology => Methodology(),
                ReportSection.ToolsAndModels => ToolsAndModels(generatorVersion),
                ReportSection.FindingsSummary => FindingsSummary(),
                ReportSection.SeverityDistribution => SeverityDistribution(),
                ReportSection.DetailedFindings => DetailedFindings(),
                ReportSection.SupportingEvidence => Evidence(),
                ReportSection.AiDisclosure => AiDisclosure(),
                ReportSection.ValidationDecisions => Decisions(),
                ReportSection.RiskPrioritization => Prioritization(),
                ReportSection.Remediation => Remediation(),
                ReportSection.Limitations => Limitations(),
                ReportSection.Conclusion => Conclusion(),
                ReportSection.References => References(),
                _ => [],
            };
            // Sampul tidak bernomor; bagian lain bernomor urut sesuai pilihan.
            sections.Add(new ReportSectionContent(section, section == ReportSection.Cover ? 0 : ++number, ReportCatalog.Title(section), blocks));
        }
        var counts = new ReportCounts(
            _included.Count(f => Group(f.Validation) == ReportFindingGroup.Validated),
            _included.Count(f => Group(f.Validation) == ReportFindingGroup.Rejected),
            _included.Count(f => Group(f.Validation) == ReportFindingGroup.Unverified),
            _included.Count);
        return new ReportDocument(1, meta, counts, sections, _included.Select(Row).ToList(), _applied.Order(StringComparer.Ordinal).ToList());
    }

    public IReadOnlyList<ReportItem> Items() => _included.Select(f => new ReportItem(f.Id, Group(f.Validation),
        Group(f.Validation) == ReportFindingGroup.Unverified ? null : f.Decisions.LastOrDefault()?.Id,
        _custom.IncludeAiHypotheses ? f.Ai?.Id : null)).ToList();

    // ------------------------------------------------------------------ bagian

    private List<ReportBlock> Cover(ReportMeta meta)
    {
        var pairs = new List<ReportPair>
        {
            new("Proyek", meta.ProjectName),
        };
        Add(pairs, "Pemilik aset", meta.AssetOwner);
        Add(pairs, "Organisasi", meta.Organization);
        Add(pairs, "Disusun oleh", meta.PreparedBy);
        Add(pairs, "Asesmen", meta.AssessmentName ?? "Semua asesmen proyek");
        if (meta.PeriodStart is { } s && meta.PeriodEnd is { } e)
        {
            pairs.Add(new("Periode", $"{Date(s)} – {Date(e)}"));
        }
        pairs.Add(new("Data dibekukan", Time(meta.GeneratedAt)));
        pairs.Add(new("Versi laporan", meta.Version.ToString(CultureInfo.InvariantCulture)));
        pairs.Add(new("Templat", ReportCatalog.Label(meta.Template)));
        pairs.Add(new("Klasifikasi", meta.Classification));
        return [new ReportBlock(BlockKind.KeyValues, Pairs: pairs)];
    }

    private List<ReportBlock> ExecutiveSummary()
    {
        var validated = Of(ReportFindingGroup.Validated);
        var open = validated.Where(f => f.Validation == ValidationStatus.Confirmed).ToList();
        var blocks = new List<ReportBlock>();
        if (Clean(_custom.ExecutiveNote) is { } note)
        {
            blocks.Add(P(R(note)));
        }
        var bySeverity = string.Join(", ", Severities.Select(s => (s, n: open.Count(f => f.Severity == s))).Where(x => x.n > 0).Select(x => $"{x.n} {SeverityLabel(x.s).ToLowerInvariant()}"));
        blocks.Add(P($"Asesmen proyek {_data.Project.Name} menghasilkan {_included.Count} temuan yang dimuat di laporan ini. "
            + $"{validated.Count} temuan telah divalidasi analis sebagai masalah nyata"
            + (open.Count > 0 ? $"; {open.Count} di antaranya masih terbuka ({bySeverity})." : "; tidak ada yang masih terbuka.")));
        var fixedCount = validated.Count(f => f.Validation == ValidationStatus.FixedVerified);
        var accepted = validated.Count(f => f.Validation == ValidationStatus.RiskAccepted);
        if (fixedCount + accepted > 0)
        {
            blocks.Add(P($"{fixedCount} temuan telah diperbaiki dan diverifikasi dengan bukti; risiko {accepted} temuan diterima pemilik dengan tanggal tinjau ulang."));
        }
        var unverified = Of(ReportFindingGroup.Unverified).Count;
        if (unverified > 0)
        {
            blocks.Add(Callout("unverified", $"{unverified} temuan belum divalidasi manusia. Temuan ini adalah hasil alat dan tidak boleh dibaca sebagai kerentanan yang terkonfirmasi."));
        }
        var top = open.Select(f => (f, p: _data.Ranking?.ByFinding.GetValueOrDefault(f.Id))).Where(x => x.p is not null).OrderBy(x => x.p!.Rank).Take(5).ToList();
        if (top.Count > 0)
        {
            blocks.Add(P("Prioritas teratas di antara temuan terbuka yang tervalidasi:"));
            blocks.Add(new ReportBlock(BlockKind.Bullets, Items: top.Select(x => $"#{x.p!.Rank} {x.f.Key} — {R(x.f.Title)} ({SeverityLabel(x.f.Severity)})").ToList()));
        }
        var tasks = _data.Remediation;
        if (tasks.Count > 0)
        {
            blocks.Add(P($"Remediasi: {tasks.Count(t => t.Status == RemediationStatus.Resolved)} dari {tasks.Count} item terselesaikan dengan verifikasi, "
                + $"{tasks.Count(t => !RemediationWorkflow.IsClosed(t.Status))} masih berjalan."));
        }
        return blocks;
    }

    private List<ReportBlock> Objectives(IReadOnlyList<ReportAssessment> assessments)
    {
        var blocks = new List<ReportBlock>();
        if (Clean(_custom.Objectives) is { } text)
        {
            blocks.Add(P(R(text)));
        }
        else
        {
            blocks.Add(P("Mengidentifikasi, memvalidasi, dan memprioritaskan kelemahan keamanan pada aset yang diotorisasi, lalu memberi rekomendasi perbaikan yang dapat ditindaklanjuti."));
        }
        if (Clean(_data.Project.Purpose) is { } purpose)
        {
            blocks.Add(new ReportBlock(BlockKind.KeyValues, Pairs: [new("Tujuan proyek", R(purpose))]));
        }
        var withPurpose = assessments.Where(a => !string.IsNullOrWhiteSpace(a.Purpose)).ToList();
        if (withPurpose.Count > 0)
        {
            blocks.Add(new ReportBlock(BlockKind.Bullets, Items: withPurpose.Select(a => $"{a.Name}: {R(a.Purpose!)}").ToList()));
        }
        return blocks;
    }

    private List<ReportBlock> Scope()
    {
        var blocks = new List<ReportBlock>();
        if (_data.Authorizations.Count == 0)
        {
            blocks.Add(Callout("warning", "Tidak ada otorisasi tercatat untuk proyek ini."));
        }
        else
        {
            blocks.Add(H("Otorisasi"));
            blocks.Add(Table(["Pemberi izin", "Berlaku", "Status", "SHA-256 dokumen"],
                _data.Authorizations.Select(a => (IReadOnlyList<string>)[R(a.Grantor), $"{Date(a.ValidFrom)} – {Date(a.ValidUntil)}",
                    a.RevokedAt is null ? "Berlaku" : $"Dicabut {Time(a.RevokedAt.Value)}", Short(a.DocumentSha256)]).ToList(), [0.3, 0.3, 0.2, 0.2]));
        }
        if (_data.Assets.Count > 0)
        {
            blocks.Add(H("Aset"));
            blocks.Add(Table(["Aset", "Jenis", "Lokasi", "Kekritisan"],
                _data.Assets.Select(a => (IReadOnlyList<string>)[R(a.Name), a.Type, R(a.Locator ?? "—"), a.Criticality is { } c ? $"{c}/5" : "Belum dinilai"]).ToList(), [0.3, 0.15, 0.4, 0.15]));
        }
        if (_data.Scope.Count > 0)
        {
            blocks.Add(H("Aturan cakupan"));
            blocks.Add(Table(["Aturan", "Jenis pola", "Pola", "Aset"],
                _data.Scope.Select(s => (IReadOnlyList<string>)[s.Type == "include" ? "Termasuk" : "Dikecualikan", s.PatternKind, R(s.Pattern), R(s.AssetName ?? "Semua aset")]).ToList(), [0.18, 0.18, 0.4, 0.24]));
        }
        blocks.Add(P("Hanya hasil alat yang cocok dengan cakupan di atas yang menjadi temuan; hasil di luar cakupan dikarantina dan tidak dilaporkan."));
        return blocks;
    }

    private List<ReportBlock> Methodology()
    {
        var method = _data.Ranking is { } r ? $"{MethodLabel(r.Method)} ({r.MethodVersion}, {WeightingLabel(r.Weighting)})" : "belum dihitung";
        return
        [
            new ReportBlock(BlockKind.Bullets, Items:
            [
                "Pengumpulan: hasil alat keamanan yang dijalankan pada aset berizin diimpor (SARIF dan format alat yang didukung). CyberNalar tidak menjalankan pemindaian atau eksploitasi.",
                "Normalisasi dan korelasi: hasil dicocokkan dengan cakupan, dinormalisasi, lalu hasil yang sama dari beberapa alat digabung menjadi satu temuan dengan jejak asalnya.",
                "Validasi manusia: setiap status temuan diputuskan analis dengan alasan tertulis; keputusan Terkonfirmasi dan Perbaikan terverifikasi wajib merujuk bukti tersimpan. Hasil alat dan keluaran AI tidak pernah mengubah status ini.",
                "Analisis AI (opsional): model bahasa lokal menyusun hipotesis berbasis bukti dan rujukan berversi; kutipan diperiksa engine dan hasilnya ditinjau analis. Lihat bagian Pengungkapan analisis AI.",
                $"Prioritas kontekstual: {method}; severity teknis dilaporkan terpisah dari peringkat.",
                "Remediasi: item perbaikan hanya untuk temuan tervalidasi; status Terselesaikan memerlukan bukti verifikasi dan persetujuan analis.",
                "Pelaporan: isi laporan dibekukan pada saat pembuatan versi dan diberi hash SHA-256; semua format ekspor dibuat dari isi beku yang sama.",
            ]),
        ];
    }

    private List<ReportBlock> ToolsAndModels(string generatorVersion)
    {
        var blocks = new List<ReportBlock> { H("Alat keamanan") };
        if (_data.Tools.Count == 0)
        {
            blocks.Add(P("Tidak ada hasil alat yang diimpor."));
        }
        else
        {
            blocks.Add(Table(["Alat", "Versi", "Format", "Parser", "Asesmen", "Diimpor", "Hasil (dalam cakupan)"],
                _data.Tools.Select(t => (IReadOnlyList<string>)[t.Tool, t.ToolVersion ?? "tidak dilaporkan", t.Format, t.ParserVersion ?? "—", R(t.AssessmentName), Time(t.ImportedAt),
                    $"{t.RawCount} ({t.InScope})"]).ToList(), [0.14, 0.12, 0.14, 0.14, 0.18, 0.16, 0.12]));
        }
        blocks.Add(H("Model AI"));
        var analyses = _included.Where(f => f.Ai is not null).Select(f => f.Ai!).ToList();
        if (analyses.Count == 0)
        {
            blocks.Add(P("Tidak ada analisis AI untuk temuan di laporan ini."));
        }
        else
        {
            blocks.Add(Table(["Model", "Penyedia", "Lokalitas", "Versi prompt", "Snapshot basis pengetahuan", "Analisis"],
                analyses.GroupBy(a => (a.ModelName, a.Provider, a.Remote, a.PromptVersion, a.KbSnapshot))
                    .Select(g => (IReadOnlyList<string>)[g.Key.ModelName, g.Key.Provider, g.Key.Remote ? "Jarak jauh" : "Lokal", g.Key.PromptVersion ?? "—", g.Key.KbSnapshot ?? "tanpa rujukan",
                        g.Count().ToString(CultureInfo.InvariantCulture)]).ToList(), [0.2, 0.15, 0.12, 0.2, 0.2, 0.13]));
        }
        var engines = _data.Tools.Select(t => t.EngineVersion).Where(v => v is not null).Distinct().ToList();
        blocks.Add(new ReportBlock(BlockKind.KeyValues, Pairs:
        [
            new("Aplikasi", $"CyberNalar {generatorVersion}"),
            new("Engine", engines.Count == 0 ? "—" : string.Join(", ", engines)),
        ]));
        return blocks;
    }

    private List<ReportBlock> FindingsSummary()
    {
        var c = (v: Of(ReportFindingGroup.Validated).Count, r: Of(ReportFindingGroup.Rejected).Count, u: Of(ReportFindingGroup.Unverified).Count);
        var rows = new List<IReadOnlyList<string>>();
        foreach (var status in ValidationOrder)
        {
            var n = _included.Count(f => f.Validation == status);
            if (n > 0)
            {
                rows.Add([ValidationPolicy.Label(status), ReportCatalog.Label(Group(status)), n.ToString(CultureInfo.InvariantCulture)]);
            }
        }
        var blocks = new List<ReportBlock>
        {
            new(BlockKind.KeyValues, Pairs:
            [
                new("Tervalidasi manusia", c.v.ToString(CultureInfo.InvariantCulture)),
                new("Belum diverifikasi", c.u.ToString(CultureInfo.InvariantCulture)),
                new("Ditolak analis", c.r.ToString(CultureInfo.InvariantCulture)),
                new("Total di laporan", _included.Count.ToString(CultureInfo.InvariantCulture)),
            ]),
            Table(["Status validasi", "Kelompok", "Jumlah"], rows, [0.45, 0.35, 0.2]),
        };
        var excluded = _data.Findings.Count - _included.Count;
        if (excluded > 0)
        {
            blocks.Add(P($"{excluded} temuan proyek tidak dimuat sesuai pilihan laporan (pemilihan temuan atau kelompok yang dikecualikan)."));
        }
        return blocks;
    }

    private List<ReportBlock> SeverityDistribution()
    {
        var rows = Severities.Select(s => (IReadOnlyList<string>)
        [
            SeverityLabel(s),
            _included.Count(f => f.Severity == s && Group(f.Validation) == ReportFindingGroup.Validated).ToString(CultureInfo.InvariantCulture),
            _included.Count(f => f.Severity == s && Group(f.Validation) == ReportFindingGroup.Unverified).ToString(CultureInfo.InvariantCulture),
            _included.Count(f => f.Severity == s && Group(f.Validation) == ReportFindingGroup.Rejected).ToString(CultureInfo.InvariantCulture),
            _included.Count(f => f.Severity == s).ToString(CultureInfo.InvariantCulture),
        ]).ToList();
        return
        [
            Table(["Severity alat", "Tervalidasi", "Belum diverifikasi", "Ditolak", "Total"], rows, [0.28, 0.18, 0.2, 0.16, 0.18]),
            P("Severity adalah tingkat yang dilaporkan alat (dipetakan importer), bukan skor prioritas dan bukan hasil validasi."),
        ];
    }

    private List<ReportBlock> DetailedFindings()
    {
        var blocks = new List<ReportBlock>();
        foreach (var group in new[] { ReportFindingGroup.Validated, ReportFindingGroup.Unverified, ReportFindingGroup.Rejected })
        {
            var items = Of(group);
            if (items.Count == 0)
            {
                continue;
            }
            blocks.Add(H($"{ReportCatalog.Label(group)} ({items.Count})"));
            if (group == ReportFindingGroup.Unverified)
            {
                blocks.Add(Callout("unverified", "Temuan di bawah ini belum divalidasi manusia. Isinya adalah hasil alat apa adanya dan dapat berupa positif palsu."));
            }
            foreach (var f in items)
            {
                blocks.Add(H($"{f.Key} · {R(f.Title)}", 3));
                var pairs = new List<ReportPair>
                {
                    new("Status validasi", $"{ValidationPolicy.Label(f.Validation)} ({ReportCatalog.Label(group)})"),
                    new("Severity alat", SeverityLabel(f.Severity)),
                };
                Add(pairs, "CWE", f.Cwes.Count == 0 ? null : string.Join(", ", f.Cwes.Select(c => $"CWE-{c}")));
                Add(pairs, "Lokasi", f.Location is null ? null : R(f.Location));
                Add(pairs, "Aset", f.Asset);
                pairs.Add(new("Dilaporkan oleh", f.Tools.Count == 0 ? "— (tanpa hasil alat terimpor)" : string.Join(", ", f.Tools)));
                pairs.Add(new("Pertama terlihat", Time(f.FirstSeen)));
                if (group != ReportFindingGroup.Unverified && f.Decisions.LastOrDefault() is { } d)
                {
                    pairs.Add(new("Keputusan analis", $"{Time(d.DecidedAt)} — {R(d.Reason)}"));
                }
                if (_data.Ranking?.ByFinding.GetValueOrDefault(f.Id) is { } p)
                {
                    pairs.Add(new("Prioritas kontekstual", $"#{p.Rank} (skor {p.Score.ToString("0.000", CultureInfo.InvariantCulture)})"));
                }
                if (_remediationByFinding.GetValueOrDefault(f.Id) is { } t)
                {
                    pairs.Add(new("Remediasi", $"{RemediationWorkflow.Label(t.Status)} · {R(t.Title)}" + (t.Due is { } due ? $" · tenggat {Date(due)}" : string.Empty)));
                }
                pairs.Add(new("Bukti", $"{f.Evidence.Count} item"));
                blocks.Add(new ReportBlock(BlockKind.KeyValues, Pairs: pairs));
                if (Clean(f.Description) is { } desc)
                {
                    blocks.Add(P(R(desc)));
                }
                if (_custom.IncludeAiHypotheses && f.Ai is { } ai)
                {
                    blocks.Add(Callout("ai", AiLine(ai)));
                }
            }
        }
        if (blocks.Count == 0)
        {
            blocks.Add(P("Tidak ada temuan yang dimuat."));
        }
        return blocks;
    }

    private List<ReportBlock> Evidence()
    {
        var blocks = new List<ReportBlock>();
        if (_custom.Evidence == EvidenceDetail.None)
        {
            blocks.Add(Table(["Temuan", "Jumlah bukti"], _included.Select(f => (IReadOnlyList<string>)[f.Key, f.Evidence.Count.ToString(CultureInfo.InvariantCulture)]).ToList(), [0.6, 0.4]));
            blocks.Add(P("Isi bukti tidak disertakan sesuai pengaturan; bukti tersimpan di workspace beserta hash-nya."));
            return blocks;
        }
        foreach (var f in _included.Where(f => f.Evidence.Count > 0))
        {
            blocks.Add(H($"{f.Key} · {R(f.Title)}", 3));
            blocks.Add(Table(["Jenis", "Asal", "Ringkasan", "Integritas", "SHA-256"],
                f.Evidence.Select(e => (IReadOnlyList<string>)[EvidenceType(e.Type), e.Origin == "import" ? "Impor alat" : "Analis", R(e.Summary ?? "—"),
                    IntegrityLabel(e.Integrity), e.Sha256 is null ? "—" : Short(e.Sha256)]).ToList(), [0.15, 0.12, 0.43, 0.13, 0.17]));
            if (_custom.Evidence != EvidenceDetail.Excerpt)
            {
                continue;
            }
            foreach (var e in f.Evidence)
            {
                if (e.IsSensitive)
                {
                    blocks.Add(P($"{EvidenceType(e.Type)}: isi tidak disertakan (bukti bertanda sensitif)."));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(e.TextContent) || string.Equals(e.TextContent.Trim(), e.Summary?.Trim(), StringComparison.Ordinal))
                {
                    continue;
                }
                var x = _redactor.Excerpt(e.TextContent, e.IsCode);
                Track(x.Applied);
                blocks.Add(new ReportBlock(BlockKind.Code, Text: x.Text));
            }
        }
        if (blocks.Count == 0)
        {
            blocks.Add(P("Temuan di laporan ini tidak memiliki bukti tersimpan."));
        }
        blocks.Add(P("Lampiran biner tidak disematkan; integritasnya dapat diperiksa dengan SHA-256 di atas."));
        return blocks;
    }

    private List<ReportBlock> AiDisclosure()
    {
        var analyses = _included.Where(f => f.Ai is not null).Select(f => (f, ai: f.Ai!)).ToList();
        var blocks = new List<ReportBlock>
        {
            Callout("ai", "Keluaran AI di laporan ini adalah hipotesis, bukan bukti. AI tidak mengonfirmasi kerentanan dan tidak mengubah status validasi; setiap status di laporan diputuskan analis."),
        };
        if (analyses.Count == 0)
        {
            blocks.Add(P("Tidak ada analisis AI untuk temuan yang dimuat di laporan ini."));
            return blocks;
        }
        var remote = analyses.Count(x => x.ai.DataLeftDevice);
        blocks.Add(new ReportBlock(BlockKind.KeyValues, Pairs:
        [
            new("Temuan dengan analisis AI", $"{analyses.Count} dari {_included.Count}"),
            new("Model", string.Join(", ", analyses.Select(x => $"{x.ai.ModelName} ({(x.ai.Remote ? "jarak jauh" : "lokal")})").Distinct())),
            new("Data keluar perangkat", remote == 0 ? "Tidak; semua analisis dijalankan lokal" : $"Ya, pada {remote} analisis dengan persetujuan proyek dan redaksi"),
            new("Ditinjau analis", $"{analyses.Count(x => x.ai.ReviewVerdict is not null)} analisis"),
            new("Hipotesis tanpa dasar bukti yang valid", $"{analyses.Count(x => x.ai.Label is null)} analisis (tidak diberi label)"),
        ]));
        if (_custom.IncludeAiHypotheses)
        {
            blocks.Add(Table(["Temuan", "Status validasi", "Hipotesis AI", "Tinjauan analis"],
                analyses.Select(x => (IReadOnlyList<string>)[x.f.Key, ValidationPolicy.Label(x.f.Validation), HypothesisLabel(x.ai.Label), ReviewLabel(x.ai.ReviewVerdict)]).ToList(),
                [0.2, 0.25, 0.3, 0.25]));
        }
        else
        {
            blocks.Add(P("Rincian hipotesis per temuan tidak disertakan sesuai pengaturan laporan."));
        }
        return blocks;
    }

    private List<ReportBlock> Decisions()
    {
        var decided = _included.Where(f => f.Decisions.Count > 0).ToList();
        if (decided.Count == 0)
        {
            return [P("Belum ada keputusan validasi untuk temuan di laporan ini.")];
        }
        return
        [
            Table(["Temuan", "Status", "Waktu", "Analis", "Alasan", "AI terlihat"],
                decided.Select(f => (f, d: f.Decisions[^1])).Select(x => (IReadOnlyList<string>)[x.f.Key, ValidationPolicy.Label(x.d.Status), Time(x.d.DecidedAt), x.d.DecidedBy,
                    R(x.d.Reason), x.d.AiSeen ? "Ya" : "Tidak"]).ToList(), [0.12, 0.14, 0.16, 0.12, 0.36, 0.1]),
            P($"Tabel memuat keputusan terakhir; riwayat lengkap ({decided.Sum(f => f.Decisions.Count)} keputusan) tersimpan append-only di workspace. "
                + "Kolom AI terlihat menandai keputusan yang diambil saat hipotesis AI ditampilkan."),
        ];
    }

    private List<ReportBlock> Prioritization()
    {
        if (_data.Ranking is not { } r)
        {
            return [P("Peringkat prioritas kontekstual belum dihitung untuk proyek ini; urutan temuan mengikuti severity alat.")];
        }
        var ranked = _included.Select(f => (f, p: r.ByFinding.GetValueOrDefault(f.Id))).Where(x => x.p is not null).OrderBy(x => x.p!.Rank).ToList();
        var blocks = new List<ReportBlock>
        {
            new(BlockKind.KeyValues, Pairs:
            [
                new("Metode", $"{MethodLabel(r.Method)} {r.MethodVersion}"),
                new("Bobot", WeightingLabel(r.Weighting)),
                new("Hipotesis AI sebagai masukan", r.UseAi ? "Ya (sebagai salah satu sinyal keyakinan bukti)" : "Tidak"),
                new("Stabilitas (Kendall τ minimum, bobot ±20%)", r.MinKendallTau is { } t ? t.ToString("0.00", CultureInfo.InvariantCulture) : "—"),
                new("Dihitung", Time(r.CreatedAt)),
            ]),
        };
        if (ranked.Count > 0)
        {
            blocks.Add(Table(["Peringkat", "Temuan", "Skor", "Severity teknis", "Severity alat", "Status"],
                ranked.Select(x => (IReadOnlyList<string>)[$"#{x.p!.Rank}", $"{x.f.Key} · {R(x.f.Title)}", x.p.Score.ToString("0.000", CultureInfo.InvariantCulture),
                    x.p.TechnicalSeverity is { } ts ? ts.ToString("0.0", CultureInfo.InvariantCulture) : "—", SeverityLabel(x.f.Severity), ReportCatalog.Label(Group(x.f.Validation))]).ToList(),
                [0.11, 0.39, 0.1, 0.14, 0.12, 0.14]));
        }
        blocks.Add(P("Peringkat adalah alat bantu urutan kerja; severity teknis ditampilkan terpisah dan tidak digantikan oleh skor. Temuan yang diputuskan bukan masalah dikeluarkan dari peringkat."));
        return blocks;
    }

    private List<ReportBlock> Remediation()
    {
        var blocks = new List<ReportBlock>();
        var keys = _included.ToDictionary(f => f.Id, f => f.Key, StringComparer.Ordinal);
        var tasks = _data.Remediation.Where(t => t.FindingIds.Any(keys.ContainsKey)).ToList();
        if (tasks.Count > 0)
        {
            blocks.Add(H("Item remediasi"));
            blocks.Add(Table(["Item", "Temuan", "Prioritas", "Penanggung jawab", "Tenggat", "Status", "Progres"],
                tasks.Select(t => (IReadOnlyList<string>)[R(t.Title), string.Join(", ", t.FindingIds.Where(keys.ContainsKey).Select(k => keys[k])), RemediationWorkflow.Label(t.Priority),
                    R(t.Assignee ?? "—"), t.Due is { } d ? Date(d) : "—", RemediationWorkflow.Label(t.Status), $"{t.Progress}%"]).ToList(),
                [0.26, 0.14, 0.1, 0.15, 0.11, 0.14, 0.1]));
        }
        var open = Of(ReportFindingGroup.Validated).Where(f => f.Validation == ValidationStatus.Confirmed).ToList();
        var untracked = open.Where(f => !_remediationByFinding.ContainsKey(f.Id)).ToList();
        if (untracked.Count > 0)
        {
            blocks.Add(H("Temuan terkonfirmasi tanpa item remediasi"));
            blocks.Add(new ReportBlock(BlockKind.Bullets, Items: untracked.Select(f => $"{f.Key} — {R(f.Title)}" + (f.Cwes.Count > 0 ? $" (rujuk CWE-{f.Cwes[0]})" : string.Empty)).ToList()));
        }
        if (_custom.IncludeAiHypotheses)
        {
            var ai = open.Where(f => f.Ai is { AiRemediation.Count: > 0 }).ToList();
            foreach (var f in ai)
            {
                blocks.Add(Callout("ai", $"Usulan remediasi AI untuk {f.Key} (belum diverifikasi; tinjau sebelum dipakai): " + string.Join(" ", f.Ai!.AiRemediation.Select(s => R(s)))));
            }
        }
        if (blocks.Count == 0)
        {
            blocks.Add(P("Tidak ada temuan tervalidasi yang memerlukan remediasi di laporan ini."));
        }
        return blocks;
    }

    private List<ReportBlock> Limitations()
    {
        var items = new List<string>
        {
            "Temuan hanya mencakup kelemahan yang dapat dideteksi oleh alat yang diimpor dan aturan yang aktif saat alat dijalankan; ketiadaan temuan bukan bukti ketiadaan kerentanan.",
            "CyberNalar tidak menjalankan pemindaian atau pengujian aktif; kualitas temuan bergantung pada konfigurasi alat oleh penguji.",
        };
        var unverified = Of(ReportFindingGroup.Unverified).Count;
        if (unverified > 0)
        {
            items.Add($"{unverified} temuan belum divalidasi manusia dan dapat berupa positif palsu.");
        }
        var notInReport = _data.Findings.Count(f => Group(f.Validation) == ReportFindingGroup.Unverified) - unverified;
        if (notInReport > 0)
        {
            items.Add($"{notInReport} temuan belum diverifikasi tidak dimuat di laporan ini.");
        }
        var assetsWithout = _data.Assets.Where(a => !a.HasImports).ToList();
        if (assetsWithout.Count > 0)
        {
            items.Add($"Aset tanpa hasil alat yang diimpor: {string.Join(", ", assetsWithout.Select(a => R(a.Name)))}.");
        }
        var excludes = _data.Scope.Count(s => s.Type != "include");
        if (excludes > 0)
        {
            items.Add($"{excludes} aturan pengecualian cakupan berlaku; bagian aset yang dikecualikan tidak dinilai.");
        }
        if (_included.Any(f => f.Ai is not null))
        {
            items.Add("Analisis AI dapat salah walau lolos pemeriksaan kutipan; pemeriksaan hanya memastikan rujukan dan kecocokan teks, bukan kebenaran penalaran.");
        }
        items.Add("Severity berasal dari alat; prioritas kontekstual bergantung pada penilaian kekritisan aset dan data intel yang tersedia saat dihitung.");
        var blocks = new List<ReportBlock> { new(BlockKind.Bullets, Items: items) };
        if (Clean(_custom.LimitationsNote) is { } note)
        {
            blocks.Add(P(R(note)));
        }
        if (_applied.Count > 0 || _custom.Redaction.RedactEmails)
        {
            blocks.Add(P("Informasi sensitif yang tidak diperlukan (nilai rahasia, kunci, path lokal" + (_custom.Redaction.RedactEmails ? ", alamat email" : string.Empty)
                + (_custom.Redaction.RedactInternalHosts ? ", host internal" : string.Empty) + ") disamarkan di laporan ini."));
        }
        return blocks;
    }

    private List<ReportBlock> Conclusion()
    {
        if (Clean(_custom.Conclusion) is { } text)
        {
            return [P(R(text))];
        }
        var open = Of(ReportFindingGroup.Validated).Count(f => f.Validation == ValidationStatus.Confirmed);
        var critical = Of(ReportFindingGroup.Validated).Count(f => f.Validation == ValidationStatus.Confirmed && f.Severity is Severity.Critical or Severity.High);
        return
        [
            P(open == 0
                ? "Tidak ada temuan tervalidasi yang masih terbuka pada saat data dibekukan."
                : $"Terdapat {open} temuan tervalidasi yang masih terbuka, {critical} di antaranya berseverity kritis atau tinggi. Perbaikan disarankan mengikuti urutan prioritas dan diverifikasi dengan bukti sebelum ditutup."),
        ];
    }

    private List<ReportBlock> References()
    {
        var items = new List<string>();
        foreach (var cwe in _included.SelectMany(f => f.Cwes).Distinct().Order())
        {
            items.Add($"MITRE CWE-{cwe}: https://cwe.mitre.org/data/definitions/{cwe}.html");
        }
        foreach (var r in _included.SelectMany(f => f.AiReferences).DistinctBy(r => (r.SourceId, r.Version, r.Uri)).OrderBy(r => r.Title, StringComparer.Ordinal))
        {
            items.Add($"{r.Title} ({r.SourceId}@{r.Version}, {r.License}): {r.Uri}");
        }
        items.Add("CyberNalar — dokumentasi metodologi: docs/03, docs/06, docs/15 di repositori proyek.");
        return [new ReportBlock(BlockKind.Bullets, Items: items)];
    }

    // ------------------------------------------------------------------ bantuan

    private ReportFindingRow Row(ReportFinding f)
    {
        var g = Group(f.Validation);
        var d = g == ReportFindingGroup.Unverified ? null : f.Decisions.LastOrDefault();
        var p = _data.Ranking?.ByFinding.GetValueOrDefault(f.Id);
        var t = _remediationByFinding.GetValueOrDefault(f.Id);
        return new ReportFindingRow(f.Key, R(f.Title), g, ReportCatalog.Label(g), f.Severity, f.Validation, ValidationPolicy.Label(f.Validation),
            f.Cwes.Count == 0 ? null : string.Join(";", f.Cwes.Select(c => $"CWE-{c}")), f.Location is null ? null : R(f.Location), f.Asset,
            string.Join(";", f.Tools), f.FirstSeen, d is null ? null : R(d.Reason), d?.DecidedAt, f.Evidence.Count,
            _custom.IncludeAiHypotheses && f.Ai is { } ai ? $"[AI, bukan bukti] {HypothesisLabel(ai.Label)}" : null,
            _custom.IncludeAiHypotheses ? f.Ai?.ModelName : null, p?.Rank, p?.Score, t is null ? null : RemediationWorkflow.Label(t.Status), t?.Due);
    }

    private string AiLine(ReportAiAnalysis ai) =>
        $"Hipotesis AI (bukan bukti): {HypothesisLabel(ai.Label)}. {(ai.Summary is null ? string.Empty : R(ai.Summary) + " ")}"
        + $"Model {ai.ModelName} ({(ai.Remote ? "jarak jauh" : "lokal")}), {Time(ai.CreatedAt)}; tinjauan analis: {ReviewLabel(ai.ReviewVerdict)}.";

    private List<ReportFinding> Of(ReportFindingGroup group) => _included.Where(f => Group(f.Validation) == group).ToList();

    private string R(string text)
    {
        var r = _redactor.Redact(text);
        Track(r.Applied);
        return r.Text;
    }

    private void Track(IEnumerable<string> applied)
    {
        foreach (var a in applied)
        {
            _applied.Add(a);
        }
    }

    private static ReportBlock P(string text) => new(BlockKind.Paragraph, Text: text);

    private static ReportBlock H(string text, int level = 2) => new(BlockKind.Heading, Text: text, Level: level);

    private static ReportBlock Callout(string tone, string text) => new(BlockKind.Callout, Text: text, Tone: tone);

    private static ReportBlock Table(IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<double> widths) =>
        new(BlockKind.Table, Table: new ReportTable(columns, rows, widths));

    private static void Add(List<ReportPair> pairs, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            pairs.Add(new ReportPair(key, value));
        }
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static readonly Severity[] Severities = [Severity.Critical, Severity.High, Severity.Medium, Severity.Low, Severity.Info, Severity.None];

    private static readonly ValidationStatus[] ValidationOrder =
    [
        ValidationStatus.Confirmed, ValidationStatus.RiskAccepted, ValidationStatus.FixedVerified, ValidationStatus.NotValidated, ValidationStatus.UnderReview,
        ValidationStatus.NeedsMoreEvidence, ValidationStatus.FalsePositive, ValidationStatus.Duplicate, ValidationStatus.NotApplicable,
    ];

    public static string SeverityLabel(Severity s) => s switch
    {
        Severity.Critical => "Kritis",
        Severity.High => "Tinggi",
        Severity.Medium => "Sedang",
        Severity.Low => "Rendah",
        Severity.Info => "Info",
        _ => "Tanpa severity",
    };

    private static string HypothesisLabel(string? label) => label switch
    {
        "likely_true_positive" => "kemungkinan positif benar",
        "likely_false_positive" => "kemungkinan positif palsu",
        "insufficient_evidence" => "bukti tidak cukup",
        null => "tanpa label (tidak didukung bukti valid)",
        _ => label,
    };

    private static string ReviewLabel(string? verdict) => verdict switch
    {
        "accepted" => "diterima",
        "rejected" => "ditolak",
        "needs_revision" => "perlu revisi",
        _ => "belum ditinjau",
    };

    private static string MethodLabel(string method) => method switch
    {
        "topsis" => "TOPSIS",
        "prio_v1" => "prio-v1",
        "severity_only" => "Severity saja",
        _ => method,
    };

    private static string WeightingLabel(string w) => w switch
    {
        "equal" => "bobot sama",
        "entropy" => "bobot entropi",
        "ahp" => "bobot AHP",
        "custom" => "bobot kustom",
        _ => w,
    };

    private static string EvidenceType(string t) => t switch
    {
        "raw_result" => "Hasil alat",
        "code_snippet" => "Potongan kode",
        "http_exchange" => "Pertukaran HTTP",
        "attachment" => "Lampiran",
        "note" => "Catatan",
        "tool_log" => "Log alat",
        _ => t,
    };

    private static string IntegrityLabel(string s) => s switch
    {
        "verified" => "Terverifikasi",
        "failed" => "Gagal",
        _ => "Belum diperiksa",
    };

    private static string Short(string? sha) => sha is null ? "—" : sha.Length > 16 ? $"{sha[..8]}…{sha[^6..]}" : sha;

    private static string Date(DateOnly d) => d.ToString("d MMM yyyy", Id);

    private static string Time(DateTimeOffset t) => t.ToUniversalTime().ToString("d MMM yyyy HH.mm", Id) + " UTC";
}
