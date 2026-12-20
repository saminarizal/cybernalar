using CommunityToolkit.Mvvm.ComponentModel;
using CyberNalar.Application.Services;

namespace CyberNalar.Desktop.ViewModels.Dialogs;

/// <summary>Catatan analis atau lampiran berkas untuk satu temuan. Lampiran disalin ke penyimpanan beralamat hash.</summary>
public sealed partial class EvidenceDialogViewModel(EvidenceService evidence, string findingId, string? attachmentPath) : DialogViewModel
{
    public const int MaxNoteLength = 20_000;

    public override string Title => IsAttachment ? "Lampirkan bukti" : "Tambah catatan analis";
    public override string ConfirmText => "Simpan bukti";

    public bool IsAttachment => attachmentPath is not null;
    public string? FileName => attachmentPath is null ? null : Path.GetFileName(attachmentPath);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CharacterCount))]
    private string _text = string.Empty;

    [ObservableProperty] private bool _isSensitive;

    public string CharacterCount => $"{Text.Length:N0} / {MaxNoteLength:N0}";

    protected override async Task<bool> OnConfirmAsync()
    {
        if (attachmentPath is not null)
        {
            await evidence.AddAttachmentAsync(findingId, attachmentPath, Text, IsSensitive).ConfigureAwait(true);
        }
        else
        {
            await evidence.AddNoteAsync(findingId, Text, IsSensitive).ConfigureAwait(true);
        }
        return true;
    }
}
