using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace CyberNalar.Desktop.Controls;

/// <summary>
/// Logo resmi CyberNalar (horizontal). Berkas logo diturunkan dari artwork asli tanpa mengubah bentuk
/// atau tipografi; varian gelap/terang dipilih mengikuti tema yang tampil. Gambar dipotong, tidak diregangkan.
/// </summary>
public sealed class BrandLogo : Image
{
    private static readonly Uri DarkUri = new("avares://CyberNalar/Assets/Brand/logo-horizontal-dark.png");
    private static readonly Uri LightUri = new("avares://CyberNalar/Assets/Brand/logo-horizontal-light.png");
    private static Bitmap? _dark;
    private static Bitmap? _light;

    public BrandLogo()
    {
        Stretch = Stretch.UniformToFill;
        AutomationProperties.SetName(this, "CyberNalar — Keamanan Siber yang Bernalar");
    }

    protected override Type StyleKeyOverride => typeof(Image);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnThemeChanged;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ActualThemeVariantChanged -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Update();

    private void Update() => Source = ActualThemeVariant == ThemeVariant.Light
        ? _light ??= Load(LightUri)
        : _dark ??= Load(DarkUri);

    private static Bitmap Load(Uri uri)
    {
        using var stream = AssetLoader.Open(uri);
        return new Bitmap(stream);
    }
}
