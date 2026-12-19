using MudBlazor;

namespace CyberNalar.Desktop.Components.Layout;

/// <summary>
/// Tema MudBlazor dari design token (design-system/tokens.json → DesignTokens.g.cs).
/// Jangan tulis heksadesimal di sini. Mode terang memakai hijau #0A7F4F (bukan hijau logo #0E9F63)
/// untuk tombol dan teks, karena hijau logo hanya 3,4:1 di atas putih (di bawah WCAG AA).
/// </summary>
public static class CyberNalarTheme
{
    private static readonly string[] Body = ["Segoe UI", "system-ui", "-apple-system", "Helvetica Neue", "sans-serif"];

    public static MudTheme Theme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = DesignTokens.LightPrimary,
            PrimaryContrastText = DesignTokens.LightOnPrimary,
            Secondary = DesignTokens.LightText2,
            Info = DesignTokens.SeverityLowLight,
            Success = DesignTokens.StatusVerifiedLight,
            Warning = DesignTokens.SeverityMediumLight,
            Error = DesignTokens.SeverityCriticalLight,
            Background = DesignTokens.LightBg,
            BackgroundGray = DesignTokens.LightElevated,
            Surface = DesignTokens.LightSurface,
            AppbarBackground = DesignTokens.LightSurface,
            AppbarText = DesignTokens.LightText,
            DrawerBackground = DesignTokens.LightSurface,
            DrawerText = DesignTokens.LightText,
            DrawerIcon = DesignTokens.LightText2,
            TextPrimary = DesignTokens.LightText,
            TextSecondary = DesignTokens.LightText2,
            ActionDefault = DesignTokens.LightText2,
            LinesDefault = DesignTokens.LightBorder,
            TableLines = DesignTokens.LightBorder,
            Divider = DesignTokens.LightBorder,
            DividerLight = DesignTokens.LightElevated,
        },
        PaletteDark = new PaletteDark
        {
            Primary = DesignTokens.DarkPrimary,
            PrimaryContrastText = DesignTokens.DarkOnPrimary,
            Secondary = DesignTokens.DarkText2,
            Info = DesignTokens.SeverityLowDark,
            Success = DesignTokens.StatusVerifiedDark,
            Warning = DesignTokens.SeverityMediumDark,
            Error = DesignTokens.SeverityCriticalDark,
            Background = DesignTokens.DarkBg,
            BackgroundGray = DesignTokens.DarkElevated,
            Surface = DesignTokens.DarkSurface,
            AppbarBackground = DesignTokens.DarkSurface,
            AppbarText = DesignTokens.DarkText,
            DrawerBackground = DesignTokens.DarkSurface,
            DrawerText = DesignTokens.DarkText,
            DrawerIcon = DesignTokens.DarkText2,
            TextPrimary = DesignTokens.DarkText,
            TextSecondary = DesignTokens.DarkText2,
            ActionDefault = DesignTokens.DarkText2,
            LinesDefault = DesignTokens.DarkBorder,
            TableLines = DesignTokens.DarkBorder,
            Divider = DesignTokens.DarkBorder,
            DividerLight = DesignTokens.DarkElevated,
        },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontFamily = Body, FontSize = "0.875rem", LineHeight = "1.5", LetterSpacing = "normal" },
            Button = new ButtonTypography { FontFamily = Body, FontSize = "0.8125rem", FontWeight = "600", TextTransform = "none", LetterSpacing = "normal" },
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "8px",
        },
    };
}
