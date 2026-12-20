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

    public async Task<string?> PickFolderAsync(string title)
    {
        if (_topLevel?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return null;
        }
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false }).ConfigureAwait(true);
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    public static readonly FilePickerFileType Pdf = new("Dokumen PDF") { Patterns = ["*.pdf"], MimeTypes = ["application/pdf"] };

    public static readonly FilePickerFileType Backup = new("Cadangan CyberNalar") { Patterns = ["*.db", "*.cnbak"] };

    public static readonly FilePickerFileType Any = FilePickerFileTypes.All;
}
