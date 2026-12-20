using System.Security.Cryptography;
using CyberNalar.Application.Abstractions;
using CyberNalar.Infrastructure.Paths;
using CyberNalar.Infrastructure.Persistence;

namespace CyberNalar.Infrastructure.Files;

/// <summary>
/// Penyimpanan beralamat konten: files/&lt;kategori&gt;/&lt;sha256&gt;. Nama asli tidak pernah dipakai sebagai path;
/// berkas disalin, di-hash saat disalin, lalu dibuat baca-saja. Berkas tidak pernah dieksekusi.
/// </summary>
public sealed class ContentStore(WorkspaceDatabase database) : IContentStore
{
    public const long MaxFileBytes = 256L * 1024 * 1024;
    private static readonly HashSet<string> Categories = ["authorizations", "evidence", "imports", "kb"];

    public async Task<StoredFile> ImportAsync(string sourcePath, string category, CancellationToken cancellationToken = default)
    {
        if (!Categories.Contains(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "Kategori berkas tidak dikenal.");
        }
        var source = new FileInfo(sourcePath);
        if (!source.Exists)
        {
            throw new FileNotFoundException("Berkas tidak ditemukan.", sourcePath);
        }
        if (source.Length > MaxFileBytes)
        {
            throw new InvalidDataException($"Berkas lebih dari {MaxFileBytes / (1024 * 1024)} MB.");
        }
        var layout = database.Layout;
        var dir = Path.Combine(layout.FilesDirectory, category);
        AppPaths.CreatePrivateDirectory(dir);
        AppPaths.CreatePrivateDirectory(layout.TempDirectory);
        var temp = Path.Combine(layout.TempDirectory, Guid.NewGuid().ToString("N"));
        string sha;
        try
        {
            await using (var input = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hasher.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
                sha = Convert.ToHexStringLower(hasher.GetHashAndReset());
            }
            var target = Path.Combine(dir, sha);
            if (File.Exists(target))
            {
                File.Delete(temp);
            }
            else
            {
                File.Move(temp, target);
                File.SetAttributes(target, FileAttributes.ReadOnly);
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
        return new StoredFile(Path.Combine("files", category, sha).Replace('\\', '/'), sha, source.Length, source.Name);
    }

    public async Task<string?> ComputeHashAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var full = database.Layout.Resolve(relativePath);
        if (!File.Exists(full))
        {
            return null;
        }
        await using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }
}
