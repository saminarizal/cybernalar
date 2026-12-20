using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace CyberNalar.Desktop.Theming;

/// <summary>
/// Menghubungkan token CyberNalar ke Fluent theme: palet Fluent dan kunci sumber daya kontrol bawaan
/// (TextBox, ComboBox, CheckBox, dsb.) diisi dari token yang sama, sehingga tidak ada nilai warna ganda.
/// </summary>
public static class FluentBridge
{
    /// <summary>Kunci Fluent → kunci token brush. Kunci yang tidak dipakai versi Fluent ini diabaikan Fluent.</summary>
    internal static readonly IReadOnlyDictionary<string, string> BrushMap = new Dictionary<string, string>
    {
        ["TextControlForeground"] = "Brush.Text.Primary",
        ["TextControlForegroundPointerOver"] = "Brush.Text.Primary",
        ["TextControlForegroundFocused"] = "Brush.Text.Primary",
        ["TextControlForegroundDisabled"] = "Brush.Text.Disabled",
        ["TextControlBackground"] = "Brush.Bg.Surface",
        ["TextControlBackgroundPointerOver"] = "Brush.Bg.Surface",
        ["TextControlBackgroundFocused"] = "Brush.Bg.Surface",
        ["TextControlBackgroundDisabled"] = "Brush.Bg.Disabled",
        ["TextControlBorderBrush"] = "Brush.Border.Strong",
        ["TextControlBorderBrushPointerOver"] = "Brush.Text.Secondary",
        ["TextControlBorderBrushFocused"] = "Brush.Border.Focus",
        ["TextControlBorderBrushDisabled"] = "Brush.Border.Default",
        ["TextControlPlaceholderForeground"] = "Brush.Text.Muted",
        ["TextControlPlaceholderForegroundPointerOver"] = "Brush.Text.Muted",
        ["TextControlPlaceholderForegroundFocused"] = "Brush.Text.Muted",
        ["TextControlPlaceholderForegroundDisabled"] = "Brush.Text.Disabled",
        ["TextControlSelectionHighlightColor"] = "Brush.Accent.Soft",
        ["ComboBoxBackground"] = "Brush.Bg.Surface",
        ["ComboBoxBackgroundPointerOver"] = "Brush.Bg.Surface",
        ["ComboBoxBackgroundPressed"] = "Brush.Bg.Surface",
        ["ComboBoxBackgroundDisabled"] = "Brush.Bg.Disabled",
        ["ComboBoxBorderBrush"] = "Brush.Border.Strong",
        ["ComboBoxBorderBrushPointerOver"] = "Brush.Text.Secondary",
        ["ComboBoxBorderBrushPressed"] = "Brush.Border.Focus",
        ["ComboBoxBorderBrushDisabled"] = "Brush.Border.Default",
        ["ComboBoxForeground"] = "Brush.Text.Primary",
        ["ComboBoxForegroundDisabled"] = "Brush.Text.Disabled",
        ["ComboBoxPlaceHolderForeground"] = "Brush.Text.Muted",
        ["ComboBoxDropDownGlyphForeground"] = "Brush.Text.Secondary",
        ["ComboBoxDropDownBackground"] = "Brush.Bg.Raised",
        ["ComboBoxDropDownBorderBrush"] = "Brush.Border.Strong",
        ["ComboBoxItemBackgroundPointerOver"] = "Brush.Bg.Hover",
        ["ComboBoxItemBackgroundSelected"] = "Brush.Accent.Soft",
        ["ComboBoxItemBackgroundSelectedPointerOver"] = "Brush.Accent.Soft",
        ["ComboBoxItemForegroundSelected"] = "Brush.Accent.Text",
        ["CheckBoxCheckBackgroundFillUnchecked"] = "Brush.Bg.Surface",
        ["CheckBoxCheckBackgroundStrokeUnchecked"] = "Brush.Border.Strong",
        ["CheckBoxCheckBackgroundFillUncheckedPointerOver"] = "Brush.Bg.Surface",
        ["CheckBoxCheckBackgroundStrokeUncheckedPointerOver"] = "Brush.Text.Secondary",
        ["CheckBoxCheckBackgroundFillChecked"] = "Brush.Accent.Default",
        ["CheckBoxCheckBackgroundStrokeChecked"] = "Brush.Accent.Default",
        ["CheckBoxCheckBackgroundFillCheckedPointerOver"] = "Brush.Accent.Hover",
        ["CheckBoxCheckBackgroundStrokeCheckedPointerOver"] = "Brush.Accent.Hover",
        ["CheckBoxCheckGlyphForegroundChecked"] = "Brush.Text.OnAccent",
        ["CheckBoxCheckGlyphForegroundCheckedPointerOver"] = "Brush.Text.OnAccent",
        ["CheckBoxForegroundUnchecked"] = "Brush.Text.Primary",
        ["CheckBoxForegroundChecked"] = "Brush.Text.Primary",
        ["CheckBoxForegroundUncheckedPointerOver"] = "Brush.Text.Primary",
        ["CheckBoxForegroundCheckedPointerOver"] = "Brush.Text.Primary",
        ["RadioButtonOuterEllipseStroke"] = "Brush.Border.Strong",
        ["RadioButtonOuterEllipseFill"] = "Brush.Bg.Surface",
        ["RadioButtonOuterEllipseCheckedStroke"] = "Brush.Accent.Default",
        ["RadioButtonOuterEllipseCheckedFill"] = "Brush.Accent.Default",
        ["RadioButtonCheckGlyphFill"] = "Brush.Text.OnAccent",
        ["RadioButtonForeground"] = "Brush.Text.Primary",
        ["ToggleSwitchFillOn"] = "Brush.Accent.Default",
        ["ToggleSwitchFillOnPointerOver"] = "Brush.Accent.Hover",
        ["ToggleSwitchFillOff"] = "Brush.Bg.Raised",
        ["ToggleSwitchStrokeOff"] = "Brush.Border.Strong",
        ["ToggleSwitchKnobFillOff"] = "Brush.Text.Secondary",
        ["ToggleSwitchKnobFillOn"] = "Brush.Text.OnAccent",
        ["ToggleSwitchContentForeground"] = "Brush.Text.Primary",
        ["CalendarDatePickerBackground"] = "Brush.Bg.Surface",
        ["CalendarDatePickerBackgroundPointerOver"] = "Brush.Bg.Surface",
        ["CalendarDatePickerBorderBrush"] = "Brush.Border.Strong",
        ["CalendarDatePickerBorderBrushPointerOver"] = "Brush.Text.Secondary",
        ["CalendarDatePickerForeground"] = "Brush.Text.Primary",
        ["CalendarDatePickerTextForeground"] = "Brush.Text.Primary",
        ["CalendarDatePickerCalendarGlyphForeground"] = "Brush.Text.Secondary",
        ["CalendarViewBackground"] = "Brush.Bg.Raised",
        ["CalendarViewBorderBrush"] = "Brush.Border.Strong",
        ["FlyoutPresenterBackground"] = "Brush.Bg.Raised",
        ["FlyoutBorderThemeBrush"] = "Brush.Border.Strong",
        ["MenuFlyoutPresenterBackground"] = "Brush.Bg.Raised",
        ["MenuFlyoutPresenterBorderBrush"] = "Brush.Border.Strong",
        ["MenuFlyoutItemBackgroundPointerOver"] = "Brush.Bg.Hover",
        ["MenuFlyoutItemForeground"] = "Brush.Text.Primary",
        ["ToolTipBackground"] = "Brush.Bg.Raised",
        ["ToolTipForeground"] = "Brush.Text.Primary",
        ["ToolTipBorderBrush"] = "Brush.Border.Strong",
        ["ListBoxItemForeground"] = "Brush.Text.Primary",
        ["ToggleButtonBackground"] = "Brush.Bg.Raised",
        ["ToggleButtonBackgroundPointerOver"] = "Brush.Bg.Hover",
        ["ToggleButtonForeground"] = "Brush.Text.Secondary",
        ["ToggleButtonBackgroundChecked"] = "Brush.Accent.Soft",
        ["ToggleButtonForegroundChecked"] = "Brush.Accent.Text",
        ["ToggleButtonBackgroundCheckedPointerOver"] = "Brush.Accent.Soft",
        ["ToggleButtonForegroundCheckedPointerOver"] = "Brush.Accent.Text",
        ["ProgressBarForeground"] = "Brush.Accent.Default",
        ["ProgressBarBackground"] = "Brush.Bg.Raised",
        ["ScrollBarThumbFill"] = "Brush.Border.Strong",
        ["TabItemHeaderForegroundSelected"] = "Brush.Text.Primary",
        ["TabItemHeaderForegroundSelectedPointerOver"] = "Brush.Text.Primary",
        ["TabItemHeaderForegroundUnselected"] = "Brush.Text.Secondary",
        ["TabItemHeaderForegroundUnselectedPointerOver"] = "Brush.Text.Primary",
        ["TabItemHeaderSelectedPipeFill"] = "Brush.Accent.Default",
        ["TabItemHeaderBackgroundUnselectedPointerOver"] = "Brush.Bg.Hover",
        ["TabItemHeaderBackgroundSelectedPointerOver"] = "Brush.Bg.Hover",
    };

    public static void Apply(Avalonia.Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var bridge = new ResourceDictionary();
        foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            var dictionary = new ResourceDictionary();
            foreach (var (fluentKey, tokenKey) in BrushMap)
            {
                if (app.TryGetResource(tokenKey, variant, out var brush) && brush is IBrush)
                {
                    dictionary[fluentKey] = brush;
                }
            }
            bridge.ThemeDictionaries[variant] = dictionary;
        }
        app.Resources.MergedDictionaries.Add(bridge);

        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent)
        {
            fluent.Palettes[ThemeVariant.Dark] = Palette(app, ThemeVariant.Dark);
            fluent.Palettes[ThemeVariant.Light] = Palette(app, ThemeVariant.Light);
        }
    }

    private static ColorPaletteResources Palette(Avalonia.Application app, ThemeVariant variant)
    {
        Color C(string key) => app.TryGetResource("Color." + key, variant, out var v) && v is Color c ? c : Colors.Transparent;
        return new ColorPaletteResources
        {
            Accent = C("Accent.Default"),
            RegionColor = C("Bg.Canvas"),
            AltHigh = C("Bg.Canvas"),
            AltMediumHigh = C("Bg.Surface"),
            AltMedium = C("Bg.Surface"),
            AltMediumLow = C("Bg.Raised"),
            AltLow = C("Bg.Subtle"),
            BaseHigh = C("Text.Primary"),
            BaseMediumHigh = C("Text.Secondary"),
            BaseMedium = C("Text.Muted"),
            BaseMediumLow = C("Border.Strong"),
            BaseLow = C("Border.Default"),
            ChromeAltLow = C("Text.Secondary"),
            ChromeBlackHigh = C("Bg.Canvas"),
            ChromeBlackMedium = C("Bg.Surface"),
            ChromeBlackMediumLow = C("Bg.Raised"),
            ChromeBlackLow = C("Bg.Subtle"),
            ChromeDisabledHigh = C("Text.Disabled"),
            ChromeDisabledLow = C("Text.Disabled"),
            ChromeGray = C("Text.Muted"),
            ChromeHigh = C("Border.Strong"),
            ChromeMedium = C("Bg.Raised"),
            ChromeMediumLow = C("Bg.Surface"),
            ChromeLow = C("Bg.Subtle"),
            ChromeWhite = C("Text.Primary"),
            ListLow = C("Bg.Hover"),
            ListMedium = C("Bg.Raised"),
            ErrorText = C("Status.Error"),
        };
    }
}
