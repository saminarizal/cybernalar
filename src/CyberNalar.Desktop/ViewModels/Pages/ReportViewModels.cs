using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Reports;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Ai;
using CyberNalar.Domain;
using CyberNalar.Domain.Findings;
using CyberNalar.Domain.Reports;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed partial class SectionChoiceViewModel(ReportSection section) : ObservableObject
{
    public ReportSection Section { get; } = section;
    public string Title => ReportCatalog.Title(Section);
    public bool IsMandatory => ReportCatalog.Mandatory.Contains(Section);
    public bool IsEditable => !IsMandatory;

    [ObservableProperty] private bool _isSelected;
}

public sealed partial class FindingChoiceViewModel(FindingListItem item) : ObservableObject
{
    public FindingListItem Item { get; } = item;
    public string Label => $"{Item.DisplayKey} · {Item.Title}";
    public string SeverityText => Labels.ForSeverity(Item.Severity).Text;
    public string SeverityTone => Labels.ForSeverity(Item.Severity).Tone;
    public ReportFindingGroup Group => ReportBuilder.Group(Item.Validation);
    public string GroupText => ReportCatalog.Label(Group);
    public string GroupTone => Group switch { ReportFindingGroup.Validated => "success", ReportFindingGroup.Rejected => "neutral", _ => "warning" };

    [ObservableProperty] private bool _isSelected = true;
}

public sealed record ContentLineViewModel(string Title, string Detail);

/// <summary>Sasaran pratinjau: draf dari kustomisasi (belum disimpan) atau versi tersimpan.</summary>
public sealed record ReportPreviewTarget(string ReportId, ReportCustomization? Draft, string? VersionId, string? ProjectId = null);

/// <summary>Kembali dari pratinjau ke penyusun: proyek, laporan, dan pengaturan yang sedang disusun (DEF-QA-06).</summary>
public sealed record ReportBuilderReturn(string ProjectId, string ReportId, ReportCustomization? Draft);

/// <summary>19 · Penyusun laporan: proyek, laporan, templat, bagian, pilihan temuan, redaksi, dan teks analis.</summary>
public sealed partial class ReportBuilderViewModel(
    ReportService reports,
    IProjectRepository projects,
    IAssessmentRepository assessments,
    IFindingQueries findings,
    UiErrorHandler errors,
    INavigationService navigation) : PageViewModel
{
    private bool _loading;

    public override string Title => "Report builder";
    public override string NavKey => "reports";

    public static IReadOnlyList<ChoiceOption<ReportTemplate>> Templates { get; } =
        Enum.GetValues<ReportTemplate>().Select(t => new ChoiceOption<ReportTemplate>(t, ReportCatalog.Label(t))).ToList();

    public static IReadOnlyList<ChoiceOption<EvidenceDetail>> EvidenceLevels { get; } =
    [
        new(EvidenceDetail.None, "Evidence count only"),
        new(EvidenceDetail.Summary, "Evidence summary and hashes"),
        new(EvidenceDetail.Excerpt, "Summary and content snippets (redacted)"),
    ];

    public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = [];
    public ObservableCollection<ChoiceOption<string?>> ReportOptions { get; } = [];
    public ObservableCollection<ChoiceOption<string?>> AssessmentOptions { get; } = [];
    public ObservableCollection<SectionChoiceViewModel> Sections { get; } = [];
    public ObservableCollection<FindingChoiceViewModel> FindingChoices { get; } = [];
    public ObservableCollection<ContentLineViewModel> Content { get; } = [];

    [ObservableProperty] private ProjectFilterOption? _selectedProject;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsNewReport))] private ChoiceOption<string?>? _selectedReport;
    [ObservableProperty] private ChoiceOption<string?>? _selectedAssessment;
    [ObservableProperty] private ChoiceOption<ReportTemplate> _template = Templates[0];
    [ObservableProperty] private string _reportTitle = string.Empty;
    [ObservableProperty] private string _organization = string.Empty;
    [ObservableProperty] private string _preparedBy = string.Empty;
    [ObservableProperty] private string _classification = "Confidential — for the asset owner";
    [ObservableProperty] private bool _includeUnverified = true;
    [ObservableProperty] private bool _includeRejected;
    [ObservableProperty] private bool _includeAiHypotheses = true;
    [ObservableProperty] private ChoiceOption<EvidenceDetail> _evidence = EvidenceLevels[1];
    [ObservableProperty] private bool _redactEmails = true;
    [ObservableProperty] private bool _redactInternalHosts;
    [ObservableProperty] private bool _includeCodeSnippets = true;
    [ObservableProperty] private string _executiveNote = string.Empty;
    [ObservableProperty] private string _objectives = string.Empty;
    [ObservableProperty] private string _limitationsNote = string.Empty;
    [ObservableProperty] private string _conclusion = string.Empty;
    [ObservableProperty] private string _frozenInfo = "No saved versions yet";

    public bool IsNewReport => SelectedReport?.Value is null;

    protected override async Task OnLoadAsync(object? parameter)
    {
        _loading = true;
        ProjectOptions.Clear();
        foreach (var p in await projects.ListAsync(ProjectFilter.Active).ConfigureAwait(true))
        {
            ProjectOptions.Add(new ProjectFilterOption(p.Project.Id, p.Project.Name));
        }
        var back = parameter as ReportBuilderReturn;
        var projectId = back?.ProjectId ?? parameter as string;
        SelectedProject = ProjectOptions.FirstOrDefault(o => o.Id == projectId) ?? ProjectOptions.FirstOrDefault();
        ApplyTemplate();
        _loading = false;
        await LoadProjectAsync().ConfigureAwait(true);
        if (back is not null && SelectedProject?.Id == back.ProjectId && ReportOptions.FirstOrDefault(r => r.Value == back.ReportId) is { } report)
        {
            _loading = true;
            SelectedReport = report;
            _loading = false;
            await LoadReportAsync().ConfigureAwait(true);
            if (back.Draft is not null)
            {
                Apply(back.Draft);
            }
        }
    }

    partial void OnSelectedProjectChanged(ProjectFilterOption? value)
    {
        if (!_loading)
        {
            _ = LoadProjectAsync();
        }
    }

    partial void OnSelectedReportChanged(ChoiceOption<string?>? value)
    {
        if (!_loading)
        {
            _ = LoadReportAsync();
        }
    }

    partial void OnTemplateChanged(ChoiceOption<ReportTemplate> value)
    {
        if (!_loading && IsNewReport)
        {
            ApplyTemplate();
        }
    }

    private async Task LoadProjectAsync()
    {
        _loading = true;
        ReportOptions.Clear();
        AssessmentOptions.Clear();
        FindingChoices.Clear();
        ReportOptions.Add(new ChoiceOption<string?>(null, "New report"));
        AssessmentOptions.Add(new ChoiceOption<string?>(null, "All project assessments"));
        if (SelectedProject?.Id is { } projectId)
        {
            foreach (var r in await reports.ListAsync(projectId).ConfigureAwait(true))
            {
                ReportOptions.Add(new ChoiceOption<string?>(r.Id, $"{r.Title} · {ReportCatalog.Label(r.Template)} · {Counted.Of(r.Versions, "version")}"));
            }
            foreach (var a in await assessments.ListAsync(projectId).ConfigureAwait(true))
            {
                AssessmentOptions.Add(new ChoiceOption<string?>(a.Assessment.Id, a.Assessment.Name));
            }
            var page = await findings.ListAsync(new FindingQuery { ProjectId = projectId, Limit = 1000 }).ConfigureAwait(true);
            foreach (var f in page.Items)
            {
                var choice = new FindingChoiceViewModel(f);
                choice.PropertyChanged += (_, _) => UpdateContent();
                FindingChoices.Add(choice);
            }
            if (string.IsNullOrWhiteSpace(ReportTitle))
            {
                ReportTitle = $"Security assessment of {SelectedProject.Name}";
            }
        }
        SelectedReport = ReportOptions[0];
        SelectedAssessment = AssessmentOptions[0];
        _loading = false;
        await LoadReportAsync().ConfigureAwait(true);
    }

    private async Task LoadReportAsync()
    {
        FrozenInfo = "No saved versions yet";
        if (SelectedReport?.Value is { } reportId)
        {
            var versions = await reports.VersionsAsync(reportId).ConfigureAwait(true);
            if (versions.FirstOrDefault() is { } last)
            {
                Apply(last.Customization);
                FrozenInfo = $"Version {last.VersionNo} frozen {last.GeneratedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"))} · {Counted.Of(last.FindingCount, "finding")}";
            }
        }
        UpdateContent();
    }

    private void ApplyTemplate()
    {
        var defaults = ReportCustomization.For(Template.Value, ReportTitle);
        IncludeUnverified = defaults.IncludeUnverified;
        Evidence = EvidenceLevels.First(e => e.Value == defaults.Evidence);
        SetSections(defaults.Sections);
    }

    private void SetSections(IReadOnlyList<ReportSection> selected)
    {
        Sections.Clear();
        foreach (var s in ReportCatalog.AllSections)
        {
            var choice = new SectionChoiceViewModel(s) { IsSelected = selected.Contains(s) || ReportCatalog.Mandatory.Contains(s) };
            choice.PropertyChanged += (_, _) => UpdateContent();
            Sections.Add(choice);
        }
        UpdateContent();
    }

    private void Apply(ReportCustomization c)
    {
        ReportTitle = c.Title;
        Organization = c.Organization ?? string.Empty;
        PreparedBy = c.PreparedBy ?? string.Empty;
        Classification = c.Classification;
        IncludeUnverified = c.IncludeUnverified;
        IncludeRejected = c.IncludeRejected;
        IncludeAiHypotheses = c.IncludeAiHypotheses;
        Evidence = EvidenceLevels.First(e => e.Value == c.Evidence);
        RedactEmails = c.Redaction.RedactEmails;
        RedactInternalHosts = c.Redaction.RedactInternalHosts;
        IncludeCodeSnippets = c.Redaction.IncludeCodeSnippets;
        ExecutiveNote = c.ExecutiveNote ?? string.Empty;
        Objectives = c.Objectives ?? string.Empty;
        LimitationsNote = c.LimitationsNote ?? string.Empty;
        Conclusion = c.Conclusion ?? string.Empty;
        SelectedAssessment = AssessmentOptions.FirstOrDefault(a => a.Value == c.AssessmentId) ?? AssessmentOptions[0];
        foreach (var f in FindingChoices)
        {
            f.IsSelected = c.FindingIds is null || c.FindingIds.Contains(f.Item.Id);
        }
        SetSections(c.Sections);
    }

    partial void OnIncludeUnverifiedChanged(bool value) => UpdateContent();

    partial void OnIncludeRejectedChanged(bool value) => UpdateContent();

    private void UpdateContent()
    {
        Content.Clear();
        var chosen = FindingChoices.Where(f => f.IsSelected).ToList();
        var validated = chosen.Count(f => f.Group == ReportFindingGroup.Validated);
        var unverified = IncludeUnverified ? chosen.Count(f => f.Group == ReportFindingGroup.Unverified) : 0;
        var rejected = IncludeRejected ? chosen.Count(f => f.Group == ReportFindingGroup.Rejected) : 0;
        var n = 0;
        foreach (var s in Sections.Where(s => s.IsSelected && s.Section != ReportSection.Cover))
        {
            var detail = s.Section switch
            {
                ReportSection.DetailedFindings => $"{validated} validated · {unverified} not verified · {rejected} rejected",
                ReportSection.FindingsSummary or ReportSection.SeverityDistribution => $"{Counted.Of(validated + unverified + rejected, "finding")}",
                ReportSection.AiDisclosure => IncludeAiHypotheses ? "with hypothesis details" : "summary only",
                _ => string.Empty,
            };
            Content.Add(new ContentLineViewModel($"{++n}. {s.Title}", detail));
        }
    }

    [RelayCommand]
    private void ResetToTemplate() => ApplyTemplate();

    [RelayCommand]
    private void SelectAllFindings()
    {
        var all = FindingChoices.All(f => f.IsSelected);
        foreach (var f in FindingChoices)
        {
            f.IsSelected = !all;
        }
    }

    public ReportCustomization BuildCustomization() => new()
    {
        Title = ReportTitle.Trim(),
        Organization = Organization,
        PreparedBy = PreparedBy,
        Classification = string.IsNullOrWhiteSpace(Classification) ? "Confidential — for the asset owner" : Classification.Trim(),
        Sections = Sections.Where(s => s.IsSelected).Select(s => s.Section).ToList(),
        AssessmentId = SelectedAssessment?.Value,
        FindingIds = FindingChoices.All(f => f.IsSelected) ? null : FindingChoices.Where(f => f.IsSelected).Select(f => f.Item.Id).ToList(),
        IncludeUnverified = IncludeUnverified,
        IncludeRejected = IncludeRejected,
        IncludeAiHypotheses = IncludeAiHypotheses,
        Evidence = Evidence.Value,
        Redaction = RedactionOptions.Default with { RedactEmails = RedactEmails, RedactInternalHosts = RedactInternalHosts, IncludeCodeSnippets = IncludeCodeSnippets },
        ExecutiveNote = ExecutiveNote,
        Objectives = Objectives,
        LimitationsNote = LimitationsNote,
        Conclusion = Conclusion,
    };

    [RelayCommand]
    private async Task PreviewAsync()
    {
        if (SelectedProject?.Id is not { } projectId)
        {
            return;
        }
        var custom = BuildCustomization();
        string? reportId = SelectedReport?.Value;
        if (reportId is null)
        {
            ReportSummary? created = null;
            if (!await errors.RunAsync(async () => created = await reports.CreateAsync(projectId, Template.Value, custom.Title, custom.AssessmentId).ConfigureAwait(true)).ConfigureAwait(true))
            {
                return;
            }
            reportId = created!.Id;
        }
        await navigation.NavigateAsync<ReportPreviewViewModel>(new ReportPreviewTarget(reportId, custom, null, projectId)).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task OpenLatestAsync() => SelectedReport?.Value is { } id ? navigation.NavigateAsync<ReportPreviewViewModel>(new ReportPreviewTarget(id, null, null, SelectedProject?.Id)) : Task.CompletedTask;
}

// ------------------------------------------------------------------ blok pratinjau

public abstract record PreviewBlock;

public sealed record PreviewHeading(string Text, bool Major) : PreviewBlock;

public sealed record PreviewParagraph(string Text) : PreviewBlock;

public sealed record PreviewBullets(IReadOnlyList<string> Items) : PreviewBlock;

public sealed record PreviewPairs(IReadOnlyList<ReportPair> Pairs) : PreviewBlock;

public sealed record PreviewCallout(string Label, string Text, string Tone) : PreviewBlock
{
    // Warna kertas tetap (bukan token tema): pratinjau meniru hasil cetak PDF/DOCX yang selalu berlatar putih.
    public IBrush Background => Tone switch { "ai" => PaperColors.AiBack, "warning" => PaperColors.WarnBack, _ => PaperColors.InfoBack };
    public IBrush Accent => Tone switch { "ai" => PaperColors.Ai, "warning" => PaperColors.Warn, _ => PaperColors.Info };
}

internal static class PaperColors
{
    public static readonly IBrush Ai = new ImmutableSolidColorBrush(Color.Parse("#6D28D9"));
    public static readonly IBrush AiBack = new ImmutableSolidColorBrush(Color.Parse("#F5F3FF"));
    public static readonly IBrush Warn = new ImmutableSolidColorBrush(Color.Parse("#B45309"));
    public static readonly IBrush WarnBack = new ImmutableSolidColorBrush(Color.Parse("#FFFBEB"));
    public static readonly IBrush Info = new ImmutableSolidColorBrush(Color.Parse("#1D4ED8"));
    public static readonly IBrush InfoBack = new ImmutableSolidColorBrush(Color.Parse("#EFF6FF"));
    public static readonly IBrush HeaderRow = new ImmutableSolidColorBrush(Color.Parse("#F3F4F6"));
    public static readonly IBrush Row = new ImmutableSolidColorBrush(Colors.White);
}

public sealed record PreviewCode(string Text) : PreviewBlock;

public sealed record PreviewTableRow(IReadOnlyList<string> Cells, bool Header)
{
    public IBrush Background => Header ? PaperColors.HeaderRow : PaperColors.Row;
}

public sealed record PreviewTable(IReadOnlyList<PreviewTableRow> Rows) : PreviewBlock;

public sealed record PreviewSection(string Title, IReadOnlyList<PreviewBlock> Blocks);

public sealed record ExportRowViewModel(ReportExportView Export, string AbsolutePath)
{
    public string FormatText => ReportCatalog.Label(Export.Format);
    public string When => Export.ExportedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"));
    public string Detail => $"Version {Export.VersionNo} · {Size(Export.SizeBytes)} · SHA-256 {Export.FileSha256?[..12]}… · {Export.ExportedBy}";
    public string FileName => Path.GetFileName(AbsolutePath);

    private static string Size(long? bytes) => bytes switch
    {
        null => "—",
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.0} KB",
        _ => $"{bytes / 1048576.0:0.0} MB",
    };
}

/// <summary>
/// 20 · Pratinjau laporan dari isi beku (versi) atau draf. Ekspor hanya dari versi tersimpan sehingga setiap berkas
/// dapat ditelusuri ke hash isinya; riwayat ekspor ditampilkan di bawah pratinjau.
/// </summary>
public sealed partial class ReportPreviewViewModel(ReportService reports, FilePickerService picker, UiErrorHandler errors, INavigationService navigation) : PageViewModel
{
    private ReportPreviewTarget? _target;
    private bool _loading;

    public override string Title => "Report preview";
    public override string NavKey => "reports";

    public ObservableCollection<ChoiceOption<string?>> VersionOptions { get; } = [];
    public ObservableCollection<PreviewSection> Sections { get; } = [];
    public ObservableCollection<ExportRowViewModel> Exports { get; } = [];
    public ObservableCollection<ReportPair> CoverPairs { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsDraft), nameof(CanExport))] private ChoiceOption<string?>? _selectedVersion;
    [ObservableProperty] private string _documentTitle = string.Empty;
    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private string _hashText = string.Empty;
    [ObservableProperty] private string _countsText = string.Empty;
    [ObservableProperty] private string _redactionText = string.Empty;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanExport))] private bool _isBusy;

    public bool IsDraft => SelectedVersion?.Value is null;
    public bool CanExport => !IsDraft && !IsBusy;
    public bool HasExports => Exports.Count > 0;

    protected override async Task OnLoadAsync(object? parameter)
    {
        _target = parameter as ReportPreviewTarget ?? throw new ArgumentException("The preview target does not exist.", nameof(parameter));
        await LoadVersionsAsync(_target.VersionId).ConfigureAwait(true);
    }

    private async Task LoadVersionsAsync(string? select)
    {
        _loading = true;
        VersionOptions.Clear();
        if (_target!.Draft is not null)
        {
            VersionOptions.Add(new ChoiceOption<string?>(null, "Preview from current data (not saved)"));
        }
        var versions = await reports.VersionsAsync(_target.ReportId).ConfigureAwait(true);
        foreach (var v in versions)
        {
            VersionOptions.Add(new ChoiceOption<string?>(v.Id, $"Version {v.VersionNo} · {v.GeneratedAt.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.GetCultureInfo("en-US"))}"));
        }
        SelectedVersion = VersionOptions.FirstOrDefault(o => o.Value == select) ?? VersionOptions.FirstOrDefault();
        _loading = false;
        await ShowAsync().ConfigureAwait(true);
        await LoadExportsAsync().ConfigureAwait(true);
    }

    partial void OnSelectedVersionChanged(ChoiceOption<string?>? value)
    {
        if (!_loading)
        {
            _ = ShowAsync();
        }
    }

    private async Task ShowAsync()
    {
        Sections.Clear();
        CoverPairs.Clear();
        if (_target is null || SelectedVersion is null)
        {
            return;
        }
        ReportPreview? preview = null;
        var ok = await errors.RunAsync(async () => preview = SelectedVersion.Value is { } versionId
            ? await reports.GetVersionAsync(versionId).ConfigureAwait(true)
            : await reports.PreviewAsync(_target.ReportId, _target.Draft!).ConfigureAwait(true)).ConfigureAwait(true);
        if (!ok || preview is null)
        {
            return;
        }
        var d = preview.Document;
        DocumentTitle = d.Meta.Title;
        Subtitle = $"{ReportCatalog.Label(d.Meta.Template)} · {d.Meta.ProjectName}";
        HashText = IsDraft ? $"Content SHA-256 (not frozen) {preview.ContentSha256[..16]}…" : $"Frozen content SHA-256 {preview.ContentSha256}";
        CountsText = $"{d.Counts.Validated} validated by a human · {d.Counts.Unverified} not verified · {d.Counts.Rejected} rejected by analysts";
        RedactionText = d.RedactionsApplied.Count == 0 ? "No sensitive information needed redaction."
            : $"Redacted during composition: {string.Join(", ", d.RedactionsApplied.Select(RedactionLabel))}.";
        foreach (var pair in d.Sections.FirstOrDefault(s => s.Section == ReportSection.Cover)?.Blocks.SelectMany(b => b.Pairs ?? []) ?? [])
        {
            CoverPairs.Add(pair);
        }
        foreach (var s in d.Sections.Where(s => s.Section != ReportSection.Cover))
        {
            Sections.Add(new PreviewSection($"{s.Number}. {s.Title}", s.Blocks.Select(Map).ToList()));
        }
    }

    private async Task LoadExportsAsync()
    {
        Exports.Clear();
        if (_target is null)
        {
            return;
        }
        foreach (var e in await reports.ExportsAsync(_target.ReportId).ConfigureAwait(true))
        {
            Exports.Add(new ExportRowViewModel(e, e.FilePath is null ? string.Empty : reports.ResolveExport(e.FilePath)));
        }
        OnPropertyChanged(nameof(HasExports));
    }

    [RelayCommand]
    private async Task SaveVersionAsync()
    {
        if (_target?.Draft is null)
        {
            return;
        }
        ReportVersionView? version = null;
        if (await errors.RunAsync(async () => version = await reports.GenerateVersionAsync(_target.ReportId, _target.Draft).ConfigureAwait(true), "Report version frozen.").ConfigureAwait(true))
        {
            await LoadVersionsAsync(version!.Id).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private Task ExportPdfAsync() => ExportAsync(ReportFormat.Pdf);

    [RelayCommand]
    private Task ExportDocxAsync() => ExportAsync(ReportFormat.Docx);

    [RelayCommand]
    private Task ExportJsonAsync() => ExportAsync(ReportFormat.Json);

    [RelayCommand]
    private Task ExportCsvAsync() => ExportAsync(ReportFormat.Csv);

    private async Task ExportAsync(ReportFormat format)
    {
        if (SelectedVersion?.Value is not { } versionId)
        {
            return;
        }
        IsBusy = true;
        try
        {
            ReportExportResult? result = null;
            if (await errors.RunAsync(async () => result = await reports.ExportAsync(versionId, format).ConfigureAwait(true), $"{ReportCatalog.Label(format)} created in the workspace.").ConfigureAwait(true))
            {
                await LoadExportsAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveCopyAsync(ExportRowViewModel? row)
    {
        if (row is null || !File.Exists(row.AbsolutePath))
        {
            return;
        }
        if (await picker.PickSaveFileAsync("Save a copy of the report", row.FileName).ConfigureAwait(true) is not { } destination)
        {
            return;
        }
        await errors.RunAsync(() => Task.Run(() => File.Copy(row.AbsolutePath, destination, overwrite: true)), $"Copy saved: {Path.GetFileName(destination)}").ConfigureAwait(true);
    }

    [RelayCommand]
    private Task BackAsync() => _target?.ProjectId is { } projectId
        ? navigation.NavigateAsync<ReportBuilderViewModel>(new ReportBuilderReturn(projectId, _target.ReportId, _target.Draft))
        : navigation.NavigateAsync<ReportBuilderViewModel>();

    private static PreviewBlock Map(ReportBlock b) => b.Kind switch
    {
        BlockKind.Heading => new PreviewHeading(b.Text ?? string.Empty, b.Level <= 2),
        BlockKind.Paragraph => new PreviewParagraph(b.Text ?? string.Empty),
        BlockKind.Bullets => new PreviewBullets((b.Items ?? []).Select(i => "• " + i).ToList()),
        BlockKind.KeyValues => new PreviewPairs(b.Pairs ?? []),
        BlockKind.Callout => new PreviewCallout(b.Tone switch
        {
            "ai" => "AI · hypothesis, not evidence",
            "unverified" => "Not verified by a human",
            "warning" => "Attention",
            _ => "Notes",
        }, b.Text ?? string.Empty, b.Tone == "ai" ? "ai" : b.Tone is "unverified" or "warning" ? "warning" : "info"),
        BlockKind.Code => new PreviewCode(b.Text ?? string.Empty),
        BlockKind.Table when b.Table is { } t => new PreviewTable([new PreviewTableRow(t.Columns, true), .. t.Rows.Select(r => new PreviewTableRow(r, false))]),
        _ => new PreviewParagraph(b.Text ?? string.Empty),
    };

    private static string RedactionLabel(string tag) => tag switch
    {
        "secrets" => "secret values",
        "local_paths" => "local paths",
        "emails" => "email",
        "internal_hosts" => "host internal",
        "truncated" => "long snippets truncated",
        "code_removed" => "code not included",
        _ => tag,
    };
}
