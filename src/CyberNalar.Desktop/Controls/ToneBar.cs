using Avalonia;
using Avalonia.Controls;

namespace CyberNalar.Desktop.Controls;

/// <summary>Bilah grafik berwarna nada (nama nada sama dengan <see cref="StatusBadge.Tones"/>).</summary>
public sealed class ToneBar : Border
{
    public static readonly StyledProperty<string> ToneProperty = AvaloniaProperty.Register<ToneBar, string>(nameof(Tone), "neutral");

    /// <summary>Panjang bilah relatif terhadap lebar yang tersedia (0–1); minimum 4 px agar nilai nol tetap terlihat.</summary>
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<ToneBar, double>(nameof(Fraction));

    static ToneBar() => AffectsMeasure<ToneBar>(FractionProperty);

    public ToneBar() => ApplyTone();

    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width * Math.Clamp(Fraction, 0, 1);
        return new Size(Math.Max(4, width), 0);
    }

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
