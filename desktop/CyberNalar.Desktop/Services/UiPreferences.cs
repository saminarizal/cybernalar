namespace CyberNalar.Desktop.Services;

/// <summary>Preferensi tampilan yang diingat antar-sesi. Mode gelap adalah default (docs/08 §2).</summary>
public sealed class UiPreferences
{
    private const string DarkKey = "ui.dark";

    public event EventHandler? Changed;

    public bool Dark
    {
        get => Preferences.Default.Get(DarkKey, true);
        set
        {
            Preferences.Default.Set(DarkKey, value);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
