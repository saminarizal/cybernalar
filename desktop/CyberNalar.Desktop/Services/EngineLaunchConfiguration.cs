using CyberNalar.Application.Engine;

namespace CyberNalar.Desktop.Services;

/// <summary>
/// Cara menjalankan AI Engine.
/// Phase 1 (pengembangan): variabel lingkungan
///   CYBERNALAR_ENGINE_PYTHON = path python di ai-engine/.venv
///   CYBERNALAR_ENGINE_DIR    = path folder ai-engine
/// Runtime terbundel di samping aplikasi menyusul di Phase 8 (packaging).
/// Bila tidak dikonfigurasi, UI menampilkan "belum dikonfigurasi" — tidak ada engine palsu.
/// </summary>
public static class EngineLaunchConfiguration
{
    public static EngineLaunchOptions? Resolve(string dataDir)
    {
        var python = Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_PYTHON");
        var engineDir = Environment.GetEnvironmentVariable("CYBERNALAR_ENGINE_DIR");
        if (string.IsNullOrWhiteSpace(python) || string.IsNullOrWhiteSpace(engineDir)
            || !File.Exists(python) || !Directory.Exists(engineDir))
        {
            return null;
        }
        return new EngineLaunchOptions(
            FileName: python,
            Arguments: ["-m", "app.main", "--log-level", "info"],
            WorkingDirectory: engineDir,
            DataDirectory: Path.Combine(dataDir, "engine"));
    }
}
