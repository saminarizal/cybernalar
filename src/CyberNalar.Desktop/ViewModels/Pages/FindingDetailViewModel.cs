using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberNalar.Application.Abstractions;
using CyberNalar.Application.Persistence;
using CyberNalar.Application.ReadModels;
using CyberNalar.Application.Services;
using CyberNalar.Desktop.Services;
using CyberNalar.Desktop.ViewModels.Dialogs;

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
/// Detail temuan: fakta dari alat dan provenansinya, status validasi analis, dan hipotesis AI dalam panel terpisah.
/// Validasi dan analisis AI hanya dibaca pada fase ini.
/// </summary>
public sealed partial class FindingDetailViewModel(
    IFindingQueries findings,
    IEvidenceRepository evidenceRepository,
    EvidenceService evidence,
    DialogService dialogs,
    FilePickerService picker,
    UiErrorHandler errors,
    INavigationService navigation) : PageViewModel
{
    private string _findingId = string.Empty;

    public override string Title => Detail?.Summary.DisplayKey ?? "Temuan";
    public override string NavKey => "findings";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Item), nameof(Description), nameof(Seen), nameof(ProjectName))]
    private FindingDetail? _detail;

    [ObservableProperty] private bool _notFound;

    public FindingItemViewModel? Item => Detail is null ? null : new FindingItemViewModel(Detail.Summary);
    public string Description => Detail?.Description ?? "Alat tidak menyertakan deskripsi.";
    public string ProjectName => Detail?.ProjectName ?? string.Empty;
    public string Seen => Detail is null ? string.Empty
        : $"Pertama terlihat {Detail.FirstSeenAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.GetCultureInfo("id-ID"))} · terakhir {Detail.LastSeenAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.GetCultureInfo("id-ID"))}";

    public ObservableCollection<ProvenanceItemViewModel> Provenance { get; } = [];
    public ObservableCollection<EvidenceItemViewModel> Evidence { get; } = [];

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
        if (Detail is null)
        {
            return;
        }
        foreach (var p in Detail.Provenance)
        {
            Provenance.Add(new ProvenanceItemViewModel(p));
        }
        foreach (var e in await evidenceRepository.ListAsync(new EvidenceQuery { FindingId = _findingId }).ConfigureAwait(true))
        {
            Evidence.Add(new EvidenceItemViewModel(e));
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
        var path = await picker.PickFileAsync("Pilih berkas bukti", [FilePickerService.Any]).ConfigureAwait(true);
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
                throw new Domain.DomainRuleException("Hash berkas bukti tidak cocok dengan catatan. Berkas mungkin telah diubah atau hilang.");
            }
        }, "Hash bukti cocok.").ConfigureAwait(true);
        await ReloadAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private Task BackAsync() => navigation.GoBackAsync();
}
