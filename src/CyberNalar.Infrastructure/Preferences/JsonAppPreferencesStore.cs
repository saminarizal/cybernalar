using System.Text.Json;
using System.Text.Json.Serialization;
using CyberNalar.Application.Abstractions;
using CyberNalar.Infrastructure.Paths;
using Microsoft.Extensions.Logging;

namespace CyberNalar.Infrastructure.Preferences;

/// <summary>Preferensi perangkat di config/preferences.json. Berkas rusak diganti nilai bawaan, bukan menghentikan aplikasi.</summary>
public sealed partial class JsonAppPreferencesStore : IAppPreferencesStore, IDisposable
{
    private readonly string _path;
    private readonly ILogger<JsonAppPreferencesStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonAppPreferencesStore(AppPaths paths, ILogger<JsonAppPreferencesStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = paths.PreferencesFile;
        _logger = logger;
        Current = Load();
    }

    public AppPreferences Current { get; private set; }

    public void Dispose() => _gate.Dispose();

    public event EventHandler<AppPreferences>? Changed;

    public async Task SaveAsync(AppPreferences preferences, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(preferences, PreferencesJsonContext.Default.AppPreferences), cancellationToken).ConfigureAwait(false);
            File.Move(tmp, _path, overwrite: true);
            Current = preferences;
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke(this, preferences);
    }

    private AppPreferences Load()
    {
        if (!File.Exists(_path))
        {
            return new AppPreferences();
        }
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(_path), PreferencesJsonContext.Default.AppPreferences) ?? new AppPreferences();
        }
        catch (JsonException ex)
        {
            LogCorrupt(ex, _path);
            return new AppPreferences();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Berkas preferensi {Path} tidak dapat dibaca; memakai nilai bawaan")]
    private partial void LogCorrupt(Exception ex, string path);
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AppPreferences))]
internal sealed partial class PreferencesJsonContext : JsonSerializerContext;
