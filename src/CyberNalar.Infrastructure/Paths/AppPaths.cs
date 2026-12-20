namespace CyberNalar.Infrastructure.Paths;

/// <summary>
/// Lokasi data aplikasi per pengguna. Dapat diganti dengan <c>CYBERNALAR_DATA_ROOT</c> (pengujian, portable).
/// Windows: %LOCALAPPDATA%\CyberNalar · macOS: ~/Library/Application Support/CyberNalar · Linux: $XDG_DATA_HOME/CyberNalar.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string? dataRootOverride = null)
    {
        DataRoot = string.IsNullOrWhiteSpace(dataRootOverride)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "CyberNalar")
            : Path.GetFullPath(dataRootOverride);
    }

    public string DataRoot { get; }

    public string ConfigDirectory => Path.Combine(DataRoot, "config");

    public string LogsDirectory => Path.Combine(DataRoot, "logs");

    public string DefaultWorkspacesDirectory => Path.Combine(DataRoot, "workspaces");

    public string PreferencesFile => Path.Combine(ConfigDirectory, "preferences.json");

    public void EnsureCreated()
    {
        foreach (var dir in new[] { DataRoot, ConfigDirectory, LogsDirectory, DefaultWorkspacesDirectory })
        {
            CreatePrivateDirectory(dir);
        }
    }

    /// <summary>Membuat folder yang hanya dapat dibaca akun pengguna (0700 di macOS/Linux; Windows mewarisi ACL profil pengguna).</summary>
    public static void CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
