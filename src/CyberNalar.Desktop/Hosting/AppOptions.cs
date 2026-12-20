namespace CyberNalar.Desktop.Hosting;

/// <summary>
/// Konfigurasi lingkungan dari appsettings.json lalu variabel lingkungan berawalan <c>CYBERNALAR_</c>
/// (mis. <c>CYBERNALAR_CyberNalar__DataRoot</c>). Tidak ada rahasia di sini.
/// </summary>
public sealed class AppOptions
{
    public const string Section = "CyberNalar";

    /// <summary>Kosong = folder data aplikasi per pengguna.</summary>
    public string DataRoot { get; set; } = string.Empty;

    public LoggingOptions Logging { get; set; } = new();

    public EngineOptions Engine { get; set; } = new();
}

public sealed class LoggingOptions
{
    public string MinimumLevel { get; set; } = "Information";

    public int RetainedFileCount { get; set; } = 14;
}

public sealed class EngineOptions
{
    /// <summary>Path interpreter Python engine; kosong = engine tidak dikonfigurasi (tidak ada engine palsu).</summary>
    public string PythonPath { get; set; } = string.Empty;

    public string EngineDirectory { get; set; } = string.Empty;
}
