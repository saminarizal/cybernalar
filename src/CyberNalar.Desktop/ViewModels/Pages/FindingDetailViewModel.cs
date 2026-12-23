using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Ai;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Ai;
using CyberNalar.Desktop.ViewModels.Dialogs;
using CyberNalar.Desktop.ViewModels.Findings;
using CyberNalar.Domain.Findings;

namespace CyberNalar.Desktop.ViewModels.Pages;

public sealed record ProvenanceItemViewModel(ProvenanceItem Item)
{
    public string Source => Path.GetFileName(Item.SourceFile);
    public string JsonPointer => Item.JsonPointer;
    public string Tool => Item.ToolName ?? "—";
    public string Hash => Labels.ShortHash(Item.SourceSha256);
    public string Rule => Item.CorrelationRule;
}

/// <summary>
/// Detail temuan: hasil mentah alat dan provenansinya, bukti, validasi analis (formulir berjustifikasi dan riwayat
/// append-only), riwayat temuan, dan hipotesis AI dalam panel terpisah (ADR-0004, ADR-0019 §6).
/// </summary>
public sealed partial class FindingDetailViewModel(
    IFindingQueries findings,
    IEvidenceRepository evidenceRepository,
    EvidenceService evidence,
    DialogService dialogs,
    FilePickerService picker,
    UiErrorHandler errors,
    ValidationService validation,
    AiAnalysisService ai,
    INavigationService navigation) : PageViewModel
{
    private string _findingId = string.Empty;

    public override string Title => Detail?.Summary.DisplayKey ?? "Findings";
    public override string NavKey => "findings";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Item), nameof(Description), nameof(Seen), nameof(ProjectName))]
    private FindingDetail? _detail;

    [ObservableProperty] private bool _notFound;

    /// <summary>Analisis AI terakhir yang selesai; id-nya dicatat pada keputusan validasi sebagai "hipotesis dilihat".</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasAiAnalysis))] private AiAnalysisDetailViewModel? _aiAnalysis;

    public bool HasAiAnalysis => AiAnalysis is not null;

    public FindingItemViewModel? Item => Detail is null ? null : new FindingItemViewModel(Detail.Summary);
    public string Description => Detail?.Description ?? "The tool did not include a description.";
    public string ProjectName => Detail?.ProjectName ?? string.Empty;
    public string Seen => Detail is null ? string.Empty
        : $"First seen {Detail.FirstSeenAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.GetCultureInfo("en-US"))} · last {Detail.LastSeenAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.GetCultureInfo("en-US"))}";

    public ObservableCollection<ProvenanceItemViewModel> Provenance { get; } = [];
    public ObservableCollection<EvidenceItemViewModel> Evidence { get; } = [];
    public ObservableCollection<RawResultViewModel> RawResults { get; } = [];
    public ObservableCollection<DecisionViewModel> Decisions { get; } = [];
    public ObservableCollection<HistoryEntryViewModel> History { get; } = [];
    public ObservableCollection<EvidenceChoiceViewModel> EvidenceChoices { get; } = [];
    public ObservableCollection<DuplicateChoice> DuplicateChoices { get; } = [];
    public IReadOnlyList<StatusChoice> StatusChoices { get; } = ValidationPolicy.Selectable.Select(s => new StatusChoice(s)).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDuplicate), nameof(NeedsRiskFields), nameof(NeedsEvidence), nameof(ReasonHint), nameof(CanSave))]
    private StatusChoice? _selectedStatus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReasonHint), nameof(CanSave))]
    private string _reason = string.Empty;

    [ObservableProperty] private DuplicateChoice? _selectedDuplicate;
    [ObservableProperty] private string _decisionOwner = string.Empty;
    [ObservableProperty] private DateTime? _reviewOn;

    public bool NeedsDuplicate => SelectedStatus?.Status == ValidationStatus.Duplicate;
    public bool NeedsRiskFields => SelectedStatus?.Status == ValidationStatus.RiskAccepted;
    public bool NeedsEvidence => SelectedStatus is { } s && ValidationPolicy.RequiresEvidence(s.Status);
    public bool HasDuplicateChoices => DuplicateChoices.Count > 0;
    public string ReasonHint => SelectedStatus is null ? "Choose a status first."
        : $"The justification must be at least {ValidationPolicy.MinimumJustificationLength(SelectedStatus.Status)} characters ({Reason.Trim().Length} now). Decisions are stored append-only and audited.";
    public bool CanSave => SelectedStatus is not null && Reason.Trim().Length >= ValidationPolicy.MinimumJustificationLength(SelectedStatus.Status);
    public string CurrentOrigin => Detail is null ? string.Empty : ValidationPolicy.IsDecided(Detail.Summary.Validation)
        ? "The current status is an analyst decision." : "Current status: a tool result not yet decided by an analyst.";
    public string VulnIds => Detail is null || Detail.VulnIds.Count == 0 ? "—" : string.Join(", ", Detail.VulnIds);

    protected override async Task OnLoadAsync(object? parameter)
    {
        if (parameter is string id)
        {
            _findingId = id;
        }
        await ReloadAsync().ConfigureAwait(true);
    }

    private async Task ReloadAsync()
    {
        Detail = await findings.GetAsync(_findingId).ConfigureAwait(true);
        NotFound = Detail is null;
        Provenance.Clear();
        Evidence.Clear();
        RawResults.Clear();
        Decisions.Clear();
        History.Clear();
        EvidenceChoices.Clear();
        DuplicateChoices.Clear();
        AiAnalysis = null;
        OnPropertyChanged(nameof(CurrentOrigin));
        OnPropertyChanged(nameof(VulnIds));
        if (Detail is null)
        {
            return;
        }
        foreach (var raw in await findings.RawResultsAsync(_findingId).ConfigureAwait(true))
        {
            RawResults.Add(new RawResultViewModel(raw));
        }
        foreach (var d in await findings.DecisionsAsync(_findingId).ConfigureAwait(true))
        {
            Decisions.Add(new DecisionViewModel(d));
        }
        foreach (var h in await findings.HistoryAsync(_findingId).ConfigureAwait(true))
        {
            History.Add(new HistoryEntryViewModel(h));
        }
        foreach (var c in await findings.DuplicateCandidatesAsync(_findingId, 20).ConfigureAwait(true))
        {
            DuplicateChoices.Add(new DuplicateChoice(c.FindingId, $"{c.DisplayKey} · {c.Title} ({c.Reason})"));
        }
        OnPropertyChanged(nameof(HasDuplicateChoices));
        foreach (var p in Detail.Provenance)
        {
            Provenance.Add(new ProvenanceItemViewModel(p));
        }
        var latest = (await ai.HistoryAsync(_findingId).ConfigureAwait(true)).FirstOrDefault(a => a.Status == "completed");
        AiAnalysis = latest is null ? null : new AiAnalysisDetailViewModel(latest);
        foreach (var e in await evidenceRepository.ListAsync(new EvidenceQuery { FindingId = _findingId }).ConfigureAwait(true))
        {
            var item = new EvidenceItemViewModel(e);
            Evidence.Add(item);
            EvidenceChoices.Add(new EvidenceChoiceViewModel(item));
        }
    }

    [RelayCommand]
    private Task OpenAiAnalyst() => Detail is null ? Task.CompletedTask
        : navigation.NavigateAsync<AiAnalystViewModel>(new AiTarget(Detail.Summary.ProjectId, _findingId));

    [RelayCommand]
    private async Task SaveValidationAsync()
    {
        if (SelectedStatus is null)
        {
            return;
        }
        var saved = await errors.RunAsync(() => validation.DecideAsync(new ValidationCommand(
            _findingId,
            SelectedStatus.Status,
            Reason,
            EvidenceChoices.Where(e => e.IsSelected).Select(e => e.Item.Id).ToList(),
            NeedsDuplicate ? SelectedDuplicate?.FindingId : null,
            NeedsRiskFields ? DecisionOwner : null,
            NeedsRiskFields && ReviewOn is { } date ? DateOnly.FromDateTime(date) : null,
            AiAnalysis?.Id)),
            $"Validation saved: {SelectedStatus}.").ConfigureAwait(true);
        if (saved)
        {
            SelectedStatus = null;
            Reason = string.Empty;
            DecisionOwner = string.Empty;
            ReviewOn = null;
            SelectedDuplicate = null;
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task AddNoteAsync()
    {
        if (await dialogs.ShowAsync(new EvidenceDialogViewModel(evidence, _findingId, null)).ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task AttachFileAsync()
    {
        var path = await picker.PickFileAsync("Choose evidence file", [FilePickerService.Any]).ConfigureAwait(true);
        if (path is not null && await dialogs.ShowAsync(new EvidenceDialogViewModel(evidence, _findingId, path)).ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task VerifyAsync(EvidenceItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }
        await errors.RunAsync(async () =>
        {
            var status = await evidence.VerifyAsync(item.Id).ConfigureAwait(true);
            if (status != Domain.Findings.IntegrityStatus.Verified)
            {
                throw new Domain.DomainRuleException("The evidence file hash does not match the record. The file may have been changed or removed.");
            }
        }, "Evidence hash matches.").ConfigureAwait(true);
        await ReloadAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private Task BackAsync() => navigation.GoBackAsync();
}
