namespace CyberNalar.Desktop.Services;

/// <summary>Lokasi data lokal (docs/02 §5). Tidak ada data yang ditulis ke folder instalasi.</summary>
public static class AppPaths
{
    public static string DataDirectory => Path.Combine(FileSystem.AppDataDirectory, "CyberNalar");

    public static string EngineDataDirectory => Path.Combine(DataDirectory, "engine");

    public static string ExportsDirectory => Path.Combine(DataDirectory, "exports");
}
