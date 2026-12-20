using Avalonia.Styling;
using CyberNalar.Application.Abstractions;

namespace CyberNalar.Desktop.Services;

/// <summary>
/// Menerapkan tema gelap/terang/sistem dan kepadatan tabel ke aplikasi, lalu menyimpannya sebagai preferensi perangkat.
/// Tinggi baris tabel memakai token ukuran kontrol (lg = nyaman, md = padat).
/// </summary>
public sealed class ThemeService(IAppPreferencesStore preferences)
{
    public ThemePreference Current => preferences.Current.Theme;

    public event EventHandler? Changed;

    public const string TableRowHeightKey = "Size.TableRow";

    public TableDensity Density => preferences.Current.Density;

    public void ApplySaved()
    {
        Apply(preferences.Current.Theme);
        ApplyDensity(preferences.Current.Density);
    }

    public async Task SetDensityAsync(TableDensity density)
    {
        ApplyDensity(density);
        await preferences.SaveAsync(preferences.Current with { Density = density }).ConfigureAwait(true);
    }

    private static void ApplyDensity(TableDensity density)
    {
        if (Avalonia.Application.Current is { } app)
        {
            var key = density == TableDensity.Compact ? "Size.Control.Md" : "Size.Control.Lg";
            if (app.TryGetResource(key, null, out var value) && value is double height)
            {
                app.Resources[TableRowHeightKey] = height;
            }
        }
    }

    public async Task SetAsync(ThemePreference theme)
    {
        Apply(theme);
        await preferences.SaveAsync(preferences.Current with { Theme = theme }).ConfigureAwait(true);
    }

    /// <summary>Beralih antara gelap dan terang berdasarkan tema yang sedang tampil.</summary>
    public Task ToggleAsync() => SetAsync(IsDarkActive ? ThemePreference.Light : ThemePreference.Dark);

    public bool IsDarkActive => Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark;

    private void Apply(ThemePreference theme)
    {
        if (Avalonia.Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                ThemePreference.Light => ThemeVariant.Light,
                ThemePreference.System => ThemeVariant.Default,
                _ => ThemeVariant.Dark,
            };
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
