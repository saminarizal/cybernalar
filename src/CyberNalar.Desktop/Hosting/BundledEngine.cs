namespace CyberNalar.Desktop.Hosting;

/// <summary>
/// Lokasi engine yang dibundel paket rilis (tools/release/bundle_engine.py):
/// Windows <c>&lt;app&gt;\engine\python\python.exe</c>; bundle macOS <c>Contents/Resources/engine/python/bin/python3</c>
/// (aplikasi berjalan dari <c>Contents/MacOS</c>). Tidak ada engine yang dibundel = <c>null</c>; aplikasi
/// lalu menampilkan engine tidak tersedia, bukan engine palsu.
/// </summary>
public static class BundledEngine
{
    public const string ManifestFileName = "engine-manifest.json";

    public static (string Python, string Directory)? Locate(string baseDirectory)
    {
        ArgumentNullException.ThrowIfNull(baseDirectory);
        foreach (var root in Candidates(baseDirectory))
        {
            var python = OperatingSystem.IsWindows()
                ? Path.Combine(root, "python", "python.exe")
                : Path.Combine(root, "python", "bin", "python3");
            if (File.Exists(python) && File.Exists(Path.Combine(root, ManifestFileName)))
            {
                return (python, root);
            }
        }
        return null;
    }

    /// <summary>
    /// Argumen engine yang dibundel: <c>-I</c> (mode terisolasi) mengabaikan variabel PYTHON* dan site-packages
    /// pengguna sehingga engine hanya memuat paket yang terverifikasi hash saat build.
    /// </summary>
    public static IReadOnlyList<string> Arguments { get; } = ["-I", "-m", "app.main", "--log-level", "info"];

    private static IEnumerable<string> Candidates(string baseDirectory)
    {
        var full = Path.GetFullPath(baseDirectory);
        yield return Path.Combine(full, "engine");
        yield return Path.GetFullPath(Path.Combine(full, "..", "Resources", "engine"));
    }
}
