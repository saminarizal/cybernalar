using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace CyberNalar.Desktop.Hosting;

/// <summary>
/// Laporan crash yang menjaga privasi: ditulis hanya ke folder log lokal (<c>logs/crash</c>), tidak pernah dikirim.
/// Isinya versi aplikasi, OS, runtime, dan jenis serta stack trace exception. Folder profil pengguna dan folder data
/// diganti penanda (<c>~</c>, <c>&lt;data&gt;</c>) sehingga nama akun dan nama workspace tidak ikut bila pengguna
/// memilih melampirkan laporan saat melapor masalah. Pesan exception tidak disertakan karena dapat memuat isi temuan.
/// </summary>
public static class CrashReporter
{
    public const int RetainedReports = 20;

    public static string? Write(Exception exception, string logsDirectory, string dataRoot, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        try
        {
            var dir = Path.Combine(logsDirectory, "crash");
            Directory.CreateDirectory(dir);
            var at = now ?? DateTimeOffset.UtcNow;
            var path = Path.Combine(dir, $"crash-{at:yyyyMMdd-HHmmss-fff}.txt");
            File.WriteAllText(path, Compose(exception, dataRoot, at), Encoding.UTF8);
            Prune(dir);
            return path;
        }
        catch (IOException)
        {
            return null; // Tidak boleh menimbulkan crash kedua.
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string Compose(Exception exception, string dataRoot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var sb = new StringBuilder()
            .AppendLine("CyberNalar — laporan crash lokal (tidak dikirim ke mana pun)")
            .AppendLine(FormattableString.Invariant($"Waktu (UTC): {at.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}"))
            .AppendLine($"Versi: {ProductVersion}")
            .AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})")
            .AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})")
            .AppendLine();
        for (var e = exception; e is not null; e = e.InnerException)
        {
            sb.AppendLine(e == exception ? $"Exception: {e.GetType().FullName}" : $"Penyebab: {e.GetType().FullName}");
            sb.AppendLine(Redact(e.StackTrace ?? "(tanpa stack trace)", dataRoot, home));
        }
        return sb.ToString();
    }

    public static string Redact(string text, string dataRoot, string home)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = text;
        // Folder data lebih spesifik daripada folder profil, jadi diganti lebih dulu.
        foreach (var (value, marker) in new[] { (dataRoot, "<data>"), (home, "~") })
        {
            if (!string.IsNullOrWhiteSpace(value) && value.Length > 3)
            {
                result = result.Replace(value.TrimEnd('/', '\\'), marker, StringComparison.OrdinalIgnoreCase);
            }
        }
        return result;
    }

    internal static string ProductVersion =>
        typeof(CrashReporter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "tidak diketahui";

    private static void Prune(string dir)
    {
        foreach (var old in new DirectoryInfo(dir).GetFiles("crash-*.txt").OrderByDescending(f => f.Name).Skip(RetainedReports))
        {
            old.Delete();
        }
    }
}
