using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace CyberNalar.Desktop.Controls;

/// <summary>
/// Lencana status/severity. <see cref="Tone"/> memilih pasangan warna token
/// (severity: critical, high, medium, low, severity-info — dengan penanda kotak; status: info, success, warning, error, neutral, ai) lewat pseudo-class.
/// </summary>
public sealed class StatusBadge : TemplatedControl
{
    public static readonly string[] Tones = ["critical", "high", "medium", "low", "severity-info", "info", "success", "warning", "error", "neutral", "ai"];

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<StatusBadge, string?>(nameof(Text));

    public static readonly StyledProperty<string> ToneProperty = AvaloniaProperty.Register<StatusBadge, string>(nameof(Tone), "neutral");

    public static readonly StyledProperty<string?> IconKindProperty = AvaloniaProperty.Register<StatusBadge, string?>(nameof(IconKind));

    public StatusBadge() => ApplyTone();

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Tone
    {
        get => GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public string? IconKind
    {
        get => GetValue(IconKindProperty);
        set => SetValue(IconKindProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ToneProperty)
        {
            ApplyTone();
        }
    }

    private void ApplyTone()
    {
        var tone = Array.IndexOf(Tones, Tone) >= 0 ? Tone : "neutral";
        foreach (var t in Tones)
        {
            PseudoClasses.Set(":" + t, t == tone);
        }
    }
}
