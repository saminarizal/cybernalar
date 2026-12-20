using Avalonia;
using Avalonia.Controls;

namespace CyberNalar.Desktop.Controls;

/// <summary>Bilah grafik berwarna nada (nama nada sama dengan <see cref="StatusBadge.Tones"/>).</summary>
public sealed class ToneBar : Border
{
    public static readonly StyledProperty<string> ToneProperty = AvaloniaProperty.Register<ToneBar, string>(nameof(Tone), "neutral");

    public ToneBar() => ApplyTone();

    public string Tone
    {
        get => GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ToneBar);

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
        foreach (var t in StatusBadge.Tones)
        {
            PseudoClasses.Set(":" + t, t == Tone);
        }
    }
}
