namespace CyberNalar.Desktop.Hosting;

/// <summary>Argumen baris perintah yang dikenali aplikasi.</summary>
public sealed record LaunchOptions
{
    /// <summary>Jalankan sampai layar pertama tampil lalu keluar (kode 0 bila tidak ada galat). Dipakai CI.</summary>
    public bool SmokeTest { get; init; }

    /// <summary>Jalankan engine lokal, cek kesehatannya, lalu keluar tanpa membuka jendela (lihat <see cref="EngineCheck"/>).</summary>
    public bool CheckEngine { get; init; }

    public IReadOnlyDictionary<string, string?> ConfigurationOverrides { get; init; } = new Dictionary<string, string?>();

    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var overrides = new Dictionary<string, string?>();
        var smoke = false;
        var checkEngine = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--smoke-test":
                    smoke = true;
                    break;
                case "--check-engine":
                    checkEngine = true;
                    break;
                case "--data-root" when i + 1 < args.Count:
                    overrides[$"{AppOptions.Section}:DataRoot"] = args[++i];
                    break;
            }
        }
        return new LaunchOptions { SmokeTest = smoke, CheckEngine = checkEngine, ConfigurationOverrides = overrides };
    }
}
