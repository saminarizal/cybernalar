using System.Globalization;
using CyberNalar.Domain;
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
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("en-US");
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
            new("Project", meta.ProjectName),
        };
        Add(pairs, "Asset owner", meta.AssetOwner);
        Add(pairs, "Organization", meta.Organization);
        Add(pairs, "Prepared by", meta.PreparedBy);
        Add(pairs, "Assessment", meta.AssessmentName ?? "All project assessments");
        if (meta.PeriodStart is { } s && meta.PeriodEnd is { } e)
        {
            pairs.Add(new("Period", $"{Date(s)} – {Date(e)}"));
        }
        pairs.Add(new("Data frozen", Time(meta.GeneratedAt)));
        pairs.Add(new("Report version", meta.Version.ToString(CultureInfo.InvariantCulture)));
        pairs.Add(new("Template", ReportCatalog.Label(meta.Template)));
        pairs.Add(new("Classification", meta.Classification));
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
        blocks.Add(P($"The {_data.Project.Name} project assessment produced {Counted.Of(_included.Count, "finding")} included in this report. "
            + $"{Counted.Of(validated.Count, "finding")} {(validated.Count == 1 ? "was" : "were")} validated by analysts as real issues"
            + (open.Count > 0 ? $"; {open.Count} of them are still open ({bySeverity})." : "; none are still open.")));
        var fixedCount = validated.Count(f => f.Validation == ValidationStatus.FixedVerified);
        var accepted = validated.Count(f => f.Validation == ValidationStatus.RiskAccepted);
        if (fixedCount + accepted > 0)
        {
            blocks.Add(P($"{Counted.Of(fixedCount, "finding")} {(fixedCount == 1 ? "was" : "were")} fixed and verified with evidence; the risk of {Counted.Of(accepted, "finding")} was accepted by the owner with a review date."));
        }
        var unverified = Of(ReportFindingGroup.Unverified).Count;
        if (unverified > 0)
        {
            blocks.Add(Callout("unverified", $"{Counted.Of(unverified, "finding")} {(unverified == 1 ? "has" : "have")} not been validated by a human. These are tool results and must not be read as confirmed vulnerabilities."));
        }
        var top = open.Select(f => (f, p: _data.Ranking?.ByFinding.GetValueOrDefault(f.Id))).Where(x => x.p is not null).OrderBy(x => x.p!.Rank).Take(5).ToList();
        if (top.Count > 0)
        {
            blocks.Add(P("Top priorities among validated open findings:"));
            blocks.Add(new ReportBlock(BlockKind.Bullets, Items: top.Select(x => $"#{x.p!.Rank} {x.f.Key} — {R(x.f.Title)} ({SeverityLabel(x.f.Severity)})").ToList()));
        }
        var tasks = _data.Remediation;
        if (tasks.Count > 0)
        {
            blocks.Add(P($"Remediation: {tasks.Count(t => t.Status == RemediationStatus.Resolved)} of {Counted.Of(tasks.Count, "item")} resolved with verification, "
                + $"{tasks.Count(t => !RemediationWorkflow.IsClosed(t.Status))} still in progress."));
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
            blocks.Add(P("Identify, validate, and prioritize security weaknesses in authorized assets, then provide actionable remediation recommendations."));
        }
        if (Clean(_data.Project.Purpose) is { } purpose)
        {
            blocks.Add(new ReportBlock(BlockKind.KeyValues, Pairs: [new("Project purpose", R(purpose))]));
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
            blocks.Add(Callout("warning", "No authorization recorded for this project."));
        }
        else
        {
            blocks.Add(H("Authorizations"));
            blocks.Add(Table(["Permission grantor", "Valid", "Status", "Document SHA-256"],
                _data.Authorizations.Select(a => (IReadOnlyList<string>)[R(a.Grantor), $"{Date(a.ValidFrom)} – {Date(a.ValidUntil)}",
                    a.RevokedAt is null ? "Valid" : $"Revoked {Time(a.RevokedAt.Value)}", Short(a.DocumentSha256)]).ToList(), [0.3, 0.3, 0.2, 0.2]));
        }
        if (_data.Assets.Count > 0)
        {
            blocks.Add(H("Asset"));
            blocks.Add(Table(["Asset", "Type", "Location", "Criticality"],
                _data.Assets.Select(a => (IReadOnlyList<string>)[R(a.Name), a.Type, R(a.Locator ?? "—"), a.Criticality is { } c ? $"{c}/5" : "Not assessed"]).ToList(), [0.3, 0.15, 0.4, 0.15]));
        }
        if (_data.Scope.Count > 0)
        {
            blocks.Add(H("Scope rules"));
            blocks.Add(Table(["Rule", "Pattern type", "Pattern", "Asset"],
                _data.Scope.Select(s => (IReadOnlyList<string>)[s.Type == "include" ? "Included" : "Excluded", s.PatternKind, R(s.Pattern), R(s.AssetName ?? "All assets")]).ToList(), [0.18, 0.18, 0.4, 0.24]));
        }
        blocks.Add(P("Only tool results that match the scope above become findings; out-of-scope results are quarantined and not reported."));
        return blocks;
    }

    private List<ReportBlock> Methodology()
    {
        var method = _data.Ranking is { } r ? $"{MethodLabel(r.Method)} ({r.MethodVersion}, {WeightingLabel(r.Weighting)})" : "not calculated";
        return
        [
            new ReportBlock(BlockKind.Bullets, Items:
            [
                "Collection: results of security tools run on authorized assets are imported (SARIF and supported tool formats). CyberNalar does not run scans or exploits.",
                "Normalization and correlation: results are matched against scope, normalized, and identical results from several tools are merged into one finding with its origin trail.",
                "Human validation: every finding status is decided by an analyst with a written reason; Confirmed and Fix verified decisions must reference stored evidence. Tool results and AI output never change this status.",
                "AI analysis (optional): a local language model drafts hypotheses grounded in evidence and versioned references; the engine checks citations and an analyst reviews the result. See the AI analysis disclosure section.",
                $"Contextual priority: {method}; technical severity is reported separately from the ranking.",
                "Remediation: fix items are only for validated findings; the Resolved status requires verification evidence and analyst approval.",
                "Reporting: report content is frozen when a version is created and given a SHA-256 hash; every export format is built from the same frozen content.",
            ]),
        ];
    }

    private List<ReportBlock> ToolsAndModels(string generatorVersion)
    {
        var blocks = new List<ReportBlock> { H("Security tools") };
        if (_data.Tools.Count == 0)
        {
            blocks.Add(P("No tool results imported."));
        }
        else
        {
            blocks.Add(Table(["Tool", "Version", "Format", "Parser", "Assessment", "Imported", "Results (in scope)"],
                _data.Tools.Select(t => (IReadOnlyList<string>)[t.Tool, t.ToolVersion ?? "not reported", t.Format, t.ParserVersion ?? "—", R(t.AssessmentName), Time(t.ImportedAt),
                    $"{t.RawCount} ({t.InScope})"]).ToList(), [0.14, 0.12, 0.14, 0.14, 0.18, 0.16, 0.12]));
        }
        blocks.Add(H("AI model"));
        var analyses = _included.Where(f => f.Ai is not null).Select(f => f.Ai!).ToList();
        if (analyses.Count == 0)
        {
            blocks.Add(P("No AI analysis for the findings in this report."));
        }
        else
        {
            blocks.Add(Table(["Model", "Provider", "Locality", "Prompt version", "Knowledge base snapshot", "Analysis"],
                analyses.GroupBy(a => (a.ModelName, a.Provider, a.Remote, a.PromptVersion, a.KbSnapshot))
                    .Select(g => (IReadOnlyList<string>)[g.Key.ModelName, g.Key.Provider, g.Key.Remote ? "Remote" : "Local", g.Key.PromptVersion ?? "—", g.Key.KbSnapshot ?? "no references",
                        g.Count().ToString(CultureInfo.InvariantCulture)]).ToList(), [0.2, 0.15, 0.12, 0.2, 0.2, 0.13]));
        }
        var engines = _data.Tools.Select(t => t.EngineVersion).Where(v => v is not null).Distinct().ToList();
        blocks.Add(new ReportBlock(BlockKind.KeyValues, Pairs:
        [
            new("Application", $"CyberNalar {generatorVersion}"),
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
                new("Validated by a human", c.v.ToString(CultureInfo.InvariantCulture)),
                new("Not verified", c.u.ToString(CultureInfo.InvariantCulture)),
                new("Rejected by analyst", c.r.ToString(CultureInfo.InvariantCulture)),
                new("Total in report", _included.Count.ToString(CultureInfo.InvariantCulture)),
            ]),
            Table(["Validation status", "Group", "Count"], rows, [0.45, 0.35, 0.2]),
        };
        var excluded = _data.Findings.Count - _included.Count;
        if (excluded > 0)
        {
            blocks.Add(P($"{excluded} project findings are not included per the report choices (finding selection or excluded groups)."));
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
            Table(["Tool severity", "Validated", "Not verified", "Rejected", "Total"], rows, [0.28, 0.18, 0.2, 0.16, 0.18]),
            P("Severity is the level reported by the tool (mapped by the importer), not a priority score and not a validation result."),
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
                blocks.Add(Callout("unverified", "The findings below have not been validated by a human. Their content is the tool result as-is and may include false positives."));
            }
            foreach (var f in items)
            {
                blocks.Add(H($"{f.Key} · {R(f.Title)}", 3));
                var pairs = new List<ReportPair>
                {
                    new("Validation status", $"{ValidationPolicy.Label(f.Validation)} ({ReportCatalog.Label(group)})"),
                    new("Tool severity", SeverityLabel(f.Severity)),
                };
                Add(pairs, "CWE", f.Cwes.Count == 0 ? null : string.Join(", ", f.Cwes.Select(c => $"CWE-{c}")));
                Add(pairs, "Location", f.Location is null ? null : R(f.Location));
                Add(pairs, "Asset", f.Asset);
                pairs.Add(new("Reported by", f.Tools.Count == 0 ? "— (no imported tool results)" : string.Join(", ", f.Tools)));
                pairs.Add(new("First seen", Time(f.FirstSeen)));
                if (group != ReportFindingGroup.Unverified && f.Decisions.LastOrDefault() is { } d)
                {
                    pairs.Add(new("Analyst decision", $"{Time(d.DecidedAt)} — {R(d.Reason)}"));
                }
                if (_data.Ranking?.ByFinding.GetValueOrDefault(f.Id) is { } p)
                {
                    pairs.Add(new("Contextual priority", $"#{p.Rank} (score {p.Score.ToString("0.000", CultureInfo.InvariantCulture)})"));
                }
                if (_remediationByFinding.GetValueOrDefault(f.Id) is { } t)
                {
                    pairs.Add(new("Remediation", $"{RemediationWorkflow.Label(t.Status)} · {R(t.Title)}" + (t.Due is { } due ? $" · due {Date(due)}" : string.Empty)));
                }
                pairs.Add(new("Evidence", $"{f.Evidence.Count} item"));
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
            blocks.Add(P("No findings included."));
        }
        return blocks;
    }

    private List<ReportBlock> Evidence()
    {
        var blocks = new List<ReportBlock>();
        if (_custom.Evidence == EvidenceDetail.None)
        {
            blocks.Add(Table(["Findings", "Evidence count"], _included.Select(f => (IReadOnlyList<string>)[f.Key, f.Evidence.Count.ToString(CultureInfo.InvariantCulture)]).ToList(), [0.6, 0.4]));
            blocks.Add(P("Evidence content is not included per the settings; evidence is stored in the workspace with its hash."));
            return blocks;
        }
        foreach (var f in _included.Where(f => f.Evidence.Count > 0))
        {
            blocks.Add(H($"{f.Key} · {R(f.Title)}", 3));
            blocks.Add(Table(["Type", "Source", "Summary", "Integrity", "SHA-256"],
                f.Evidence.Select(e => (IReadOnlyList<string>)[EvidenceType(e.Type), e.Origin == "import" ? "Import tools" : "Analyst", R(e.Summary ?? "—"),
                    IntegrityLabel(e.Integrity), e.Sha256 is null ? "—" : Short(e.Sha256)]).ToList(), [0.15, 0.12, 0.43, 0.13, 0.17]));
            if (_custom.Evidence != EvidenceDetail.Excerpt)
            {
                continue;
            }
            foreach (var e in f.Evidence)
            {
                if (e.IsSensitive)
                {
                    blocks.Add(P($"{EvidenceType(e.Type)}: content not included (evidence marked sensitive)."));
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
            blocks.Add(P("The findings in this report have no stored evidence."));
        }
        blocks.Add(P("Binary attachments are not embedded; their integrity can be checked with the SHA-256 above."));
        return blocks;
    }

    private List<ReportBlock> AiDisclosure()
    {
        var analyses = _included.Where(f => f.Ai is not null).Select(f => (f, ai: f.Ai!)).ToList();
        var blocks = new List<ReportBlock>
        {
            Callout("ai", "AI output in this report is a hypothesis, not evidence. AI does not confirm vulnerabilities and does not change validation status; every status in the report was decided by an analyst."),
        };
        if (analyses.Count == 0)
        {
            blocks.Add(P("No AI analysis for the findings included in this report."));
            return blocks;
        }
        var remote = analyses.Count(x => x.ai.DataLeftDevice);
        blocks.Add(new ReportBlock(BlockKind.KeyValues, Pairs:
        [
            new("Findings with AI analysis", $"{analyses.Count} of {_included.Count}"),
            new("Model", string.Join(", ", analyses.Select(x => $"{x.ai.ModelName} ({(x.ai.Remote ? "jarak jauh" : "lokal")})").Distinct())),
            new("Data leaving the device", remote == 0 ? "No; all analysis runs locally" : $"Yes, in {Counted.Of(remote, "analysis", "analyses")} with project consent and redaction"),
            new("Reviewed by analyst", $"{Counted.Of(analyses.Count(x => x.ai.ReviewVerdict is not null), "analysis", "analyses")}"),
            new("Hypothesis without a valid evidence basis", $"{Counted.Of(analyses.Count(x => x.ai.Label is null), "analysis", "analyses")} (not labeled)"),
        ]));
        if (_custom.IncludeAiHypotheses)
        {
            blocks.Add(Table(["Findings", "Validation status", "AI hypothesis", "Analyst review"],
                analyses.Select(x => (IReadOnlyList<string>)[x.f.Key, ValidationPolicy.Label(x.f.Validation), HypothesisLabel(x.ai.Label), ReviewLabel(x.ai.ReviewVerdict)]).ToList(),
                [0.2, 0.25, 0.3, 0.25]));
        }
        else
        {
            blocks.Add(P("Per-finding hypothesis details are not included per the report settings."));
        }
        return blocks;
    }

    private List<ReportBlock> Decisions()
    {
        var decided = _included.Where(f => f.Decisions.Count > 0).ToList();
        if (decided.Count == 0)
        {
            return [P("No validation decisions for the findings in this report yet.")];
        }
        return
        [
            Table(["Findings", "Status", "Time", "Analyst", "Reason", "AI viewed"],
                decided.Select(f => (f, d: f.Decisions[^1])).Select(x => (IReadOnlyList<string>)[x.f.Key, ValidationPolicy.Label(x.d.Status), Time(x.d.DecidedAt), x.d.DecidedBy,
                    R(x.d.Reason), x.d.AiSeen ? "Ya" : "No"]).ToList(), [0.12, 0.14, 0.16, 0.12, 0.36, 0.1]),
            P($"The table shows the latest decision; the full history ({Counted.Of(decided.Sum(f => f.Decisions.Count), "decision")}) is stored append-only in the workspace. "
                + "The AI viewed column marks decisions made while an AI hypothesis was shown."),
        ];
    }

    private List<ReportBlock> Prioritization()
    {
        if (_data.Ranking is not { } r)
        {
            return [P("No contextual priority ranking has been calculated for this project yet; findings are ordered by tool severity.")];
        }
        var ranked = _included.Select(f => (f, p: r.ByFinding.GetValueOrDefault(f.Id))).Where(x => x.p is not null).OrderBy(x => x.p!.Rank).ToList();
        var blocks = new List<ReportBlock>
        {
            new(BlockKind.KeyValues, Pairs:
            [
                new("Method", $"{MethodLabel(r.Method)} {r.MethodVersion}"),
                new("Weight", WeightingLabel(r.Weighting)),
                new("AI hypothesis as input", r.UseAi ? "Yes (as one evidence confidence signal)" : "No"),
                new("Stability (minimum Kendall τ, weights ±20%)", r.MinKendallTau is { } t ? t.ToString("0.00", CultureInfo.InvariantCulture) : "—"),
                new("Counted", Time(r.CreatedAt)),
            ]),
        };
        if (ranked.Count > 0)
        {
            blocks.Add(Table(["Rank", "Findings", "Score", "Technical severity", "Tool severity", "Status"],
                ranked.Select(x => (IReadOnlyList<string>)[$"#{x.p!.Rank}", $"{x.f.Key} · {R(x.f.Title)}", x.p.Score.ToString("0.000", CultureInfo.InvariantCulture),
                    x.p.TechnicalSeverity is { } ts ? ts.ToString("0.0", CultureInfo.InvariantCulture) : "—", SeverityLabel(x.f.Severity), ReportCatalog.Label(Group(x.f.Validation))]).ToList(),
                [0.11, 0.39, 0.1, 0.14, 0.12, 0.14]));
        }
        blocks.Add(P("The ranking helps order the work; technical severity is shown separately and is not replaced by the score. Findings decided not to be issues are excluded from the ranking."));
        return blocks;
    }

    private List<ReportBlock> Remediation()
    {
        var blocks = new List<ReportBlock>();
        var keys = _included.ToDictionary(f => f.Id, f => f.Key, StringComparer.Ordinal);
        var tasks = _data.Remediation.Where(t => t.FindingIds.Any(keys.ContainsKey)).ToList();
        if (tasks.Count > 0)
        {
            blocks.Add(H("Remediation items"));
            blocks.Add(Table(["Item", "Findings", "Priority", "Assignee", "Due date", "Status", "Progress"],
                tasks.Select(t => (IReadOnlyList<string>)[R(t.Title), string.Join(", ", t.FindingIds.Where(keys.ContainsKey).Select(k => keys[k])), RemediationWorkflow.Label(t.Priority),
                    R(t.Assignee ?? "—"), t.Due is { } d ? Date(d) : "—", RemediationWorkflow.Label(t.Status), $"{t.Progress}%"]).ToList(),
                [0.26, 0.14, 0.1, 0.15, 0.11, 0.14, 0.1]));
        }
        var open = Of(ReportFindingGroup.Validated).Where(f => f.Validation == ValidationStatus.Confirmed).ToList();
        var untracked = open.Where(f => !_remediationByFinding.ContainsKey(f.Id)).ToList();
        if (untracked.Count > 0)
        {
            blocks.Add(H("Confirmed findings without remediation items"));
            blocks.Add(new ReportBlock(BlockKind.Bullets, Items: untracked.Select(f => $"{f.Key} — {R(f.Title)}" + (f.Cwes.Count > 0 ? $" (see CWE-{f.Cwes[0]})" : string.Empty)).ToList()));
        }
        if (_custom.IncludeAiHypotheses)
        {
            var ai = open.Where(f => f.Ai is { AiRemediation.Count: > 0 }).ToList();
            foreach (var f in ai)
            {
                blocks.Add(Callout("ai", $"AI remediation suggestion for {f.Key} (not verified; review before use): " + string.Join(" ", f.Ai!.AiRemediation.Select(s => R(s)))));
            }
        }
        if (blocks.Count == 0)
        {
            blocks.Add(P("No validated findings in this report need remediation."));
        }
        return blocks;
    }

    private List<ReportBlock> Limitations()
    {
        var items = new List<string>
        {
            "Findings only cover weaknesses detectable by the imported tools and the rules active when the tools ran; the absence of findings is not evidence that no vulnerabilities exist.",
            "CyberNalar does not run scans or active tests; finding quality depends on how the tester configured the tools.",
        };
        var unverified = Of(ReportFindingGroup.Unverified).Count;
        if (unverified > 0)
        {
            items.Add($"{Counted.Of(unverified, "finding")} {(unverified == 1 ? "has" : "have")} not been validated by a human and may be false positives.");
        }
        var notInReport = _data.Findings.Count(f => Group(f.Validation) == ReportFindingGroup.Unverified) - unverified;
        if (notInReport > 0)
        {
            items.Add($"{notInReport} unverified findings are not included in this report.");
        }
        var assetsWithout = _data.Assets.Where(a => !a.HasImports).ToList();
        if (assetsWithout.Count > 0)
        {
            items.Add($"Assets without imported tool results: {string.Join(", ", assetsWithout.Select(a => R(a.Name)))}.");
        }
        var excludes = _data.Scope.Count(s => s.Type != "include");
        if (excludes > 0)
        {
            items.Add($"{excludes} scope exclusion rules apply; excluded parts of assets were not assessed.");
        }
        if (_included.Any(f => f.Ai is not null))
        {
            items.Add("AI analysis can be wrong even when it passes the citation check; the check only confirms references and text matches, not the correctness of the reasoning.");
        }
        items.Add("Severity comes from the tool; contextual priority depends on the asset criticality assessment and the threat intel data available when it was calculated.");
        var blocks = new List<ReportBlock> { new(BlockKind.Bullets, Items: items) };
        if (Clean(_custom.LimitationsNote) is { } note)
        {
            blocks.Add(P(R(note)));
        }
        if (_applied.Count > 0 || _custom.Redaction.RedactEmails)
        {
            blocks.Add(P("Unneeded sensitive information (secret values, keys, local paths" + (_custom.Redaction.RedactEmails ? ", email addresses" : string.Empty)
                + (_custom.Redaction.RedactInternalHosts ? ", host internal" : string.Empty) + ") redacted in this report."));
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
                ? "No validated findings were still open when the data was frozen."
                : $"There are {open} validated findings still open, {critical} of them critical or high severity. Fixes should follow the priority order and be verified with evidence before closing."),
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
        items.Add("CyberNalar — methodology documentation: docs/03, docs/06, docs/15 in the project repository.");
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
            _custom.IncludeAiHypotheses && f.Ai is { } ai ? $"[AI, not evidence] {HypothesisLabel(ai.Label)}" : null,
            _custom.IncludeAiHypotheses ? f.Ai?.ModelName : null, p?.Rank, p?.Score, t is null ? null : RemediationWorkflow.Label(t.Status), t?.Due);
    }

    private string AiLine(ReportAiAnalysis ai) =>
        $"AI hypothesis (not evidence): {HypothesisLabel(ai.Label)}. {(ai.Summary is null ? string.Empty : R(ai.Summary) + " ")}"
        + $"Model {ai.ModelName} ({(ai.Remote ? "jarak jauh" : "lokal")}), {Time(ai.CreatedAt)}; analyst review: {ReviewLabel(ai.ReviewVerdict)}.";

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
        Severity.Critical => "Critical",
        Severity.High => "High",
        Severity.Medium => "Medium",
        Severity.Low => "Low",
        Severity.Info => "Info",
        _ => "No severity",
    };

    private static string HypothesisLabel(string? label) => label switch
    {
        "likely_true_positive" => "likely true positive",
        "likely_false_positive" => "likely false positive",
        "insufficient_evidence" => "insufficient evidence",
        null => "no label (not supported by valid evidence)",
        _ => label,
    };

    private static string ReviewLabel(string? verdict) => verdict switch
    {
        "accepted" => "accepted",
        "rejected" => "rejected",
        "needs_revision" => "needs revision",
        _ => "not reviewed",
    };

    private static string MethodLabel(string method) => method switch
    {
        "topsis" => "TOPSIS",
        "prio_v1" => "prio-v1",
        "severity_only" => "Severity only",
        _ => method,
    };

    private static string WeightingLabel(string w) => w switch
    {
        "equal" => "equal weights",
        "entropy" => "entropy weights",
        "ahp" => "AHP weights",
        "custom" => "custom weights",
        _ => w,
    };

    private static string EvidenceType(string t) => t switch
    {
        "raw_result" => "Tool result",
        "code_snippet" => "Code snippet",
        "http_exchange" => "HTTP exchange",
        "attachment" => "Attachment",
        "note" => "Notes",
        "tool_log" => "Tool log",
        _ => t,
    };

    private static string IntegrityLabel(string s) => s switch
    {
        "verified" => "Verified",
        "failed" => "Failed",
        _ => "Not checked",
    };

    private static string Short(string? sha) => sha is null ? "—" : sha.Length > 16 ? $"{sha[..8]}…{sha[^6..]}" : sha;

    private static string Date(DateOnly d) => d.ToString("d MMM yyyy", Id);

    private static string Time(DateTimeOffset t) => t.ToUniversalTime().ToString("d MMM yyyy HH:mm", Id) + " UTC";
}
