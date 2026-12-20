using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace CyberNalar.Desktop.Controls;

/// <summary>
/// Ikon garis dari pustaka Figma (kanvas 24×24, stroke 1.75, ujung bulat). Geometri diambil dari sumber daya
/// "Icon.&lt;kind&gt;" yang dihasilkan scripts/build_icons.py, lalu diskalakan ke ukuran kontrol.
/// </summary>
public sealed class Icon : Control
{
    private const double Canvas = 24;

    public static readonly StyledProperty<string?> KindProperty = AvaloniaProperty.Register<Icon, string?>(nameof(Kind));

    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();

    public static readonly StyledProperty<double> StrokeThicknessProperty = AvaloniaProperty.Register<Icon, double>(nameof(StrokeThickness), 1.75);

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, ForegroundProperty, StrokeThicknessProperty);
        WidthProperty.OverrideDefaultValue<Icon>(20);
        HeightProperty.OverrideDefaultValue<Icon>(20);
        FocusableProperty.OverrideDefaultValue<Icon>(false);
    }

    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty)
        {
            ResolveKind();
        }
    }

    protected override void OnAttachedToLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        ResolveKind();
    }

    private void ResolveKind()
    {
        if (Kind is { Length: > 0 } kind && this.TryFindResource("Icon." + kind, out var resource) && resource is Geometry geometry)
        {
            Data = geometry;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (Data is null || Foreground is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }
        var scale = Math.Min(Bounds.Width, Bounds.Height) / Canvas;
        var offsetX = (Bounds.Width - (Canvas * scale)) / 2;
        var offsetY = (Bounds.Height - (Canvas * scale)) / 2;
        var pen = new Pen(Foreground, StrokeThickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY)))
        {
            context.DrawGeometry(null, pen, Data);
        }
    }
}
