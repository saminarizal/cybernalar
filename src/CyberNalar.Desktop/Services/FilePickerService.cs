using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace CyberNalar.Desktop.Services;

/// <summary>Dialog berkas/folder OS lewat IStorageProvider. Hanya path lokal yang diterima.</summary>
public sealed class FilePickerService
{
    private TopLevel? _topLevel;

    public void Attach(TopLevel topLevel) => _topLevel = topLevel;

    public async Task<string?> PickFileAsync(string title, IReadOnlyList<FilePickerFileType>? types = null)
    {
        if (_topLevel?.StorageProvider is not { CanOpen: true } storage)
        {
            return null;
        }
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = types }).ConfigureAwait(true);
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<FilePickerFileType>? types = null)
    {
        if (_topLevel?.StorageProvider is not { CanOpen: true } storage)
        {
            return [];
        }
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = true, FileTypeFilter = types }).ConfigureAwait(true);
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        if (_topLevel?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return null;
        }
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false }).ConfigureAwait(true);
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    /// <summary>Dialog simpan berkas; mengembalikan path lokal tujuan atau null bila dibatalkan.</summary>
    public async Task<string?> PickSaveFileAsync(string title, string suggestedName)
    {
        if (_topLevel?.StorageProvider is not { CanSave: true } storage)
        {
            return null;
        }
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(suggestedName).TrimStart('.'),
            ShowOverwritePrompt = true,
        }).ConfigureAwait(true);
        return file?.TryGetLocalPath();
    }

    public static readonly FilePickerFileType Pdf = new("Dokumen PDF") { Patterns = ["*.pdf"], MimeTypes = ["application/pdf"] };

    public static readonly FilePickerFileType Backup = new("Cadangan CyberNalar") { Patterns = ["*.db", "*.cnbak"] };

    public static readonly FilePickerFileType Any = FilePickerFileTypes.All;

    /// <summary>Laporan alat: SARIF 2.1.0 dan JSON asli Semgrep, Bandit, Trivy, OSV-Scanner, ZAP.</summary>
    public static readonly FilePickerFileType Reports = new("Laporan alat (SARIF, JSON)") { Patterns = ["*.sarif", "*.json", "*.sarif.json"], MimeTypes = ["application/json", "application/sarif+json"] };
}
