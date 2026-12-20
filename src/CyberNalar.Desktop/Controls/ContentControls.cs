using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace CyberNalar.Desktop.Controls;

/// <summary>Judul halaman dengan subjudul; Content berisi tombol aksi di kanan.</summary>
public sealed class PageHeader : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<PageHeader, string?>(nameof(Title));
    public static readonly StyledProperty<string?> SubtitleProperty = AvaloniaProperty.Register<PageHeader, string?>(nameof(Subtitle));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Subtitle { get => GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
}

/// <summary>Keadaan kosong: ikon, judul, penjelasan, dan aksi (Content).</summary>
public sealed class EmptyState : ContentControl
{
    public static readonly StyledProperty<string?> IconKindProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(IconKind), "info");
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));
    public static readonly StyledProperty<string?> MessageProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Message));

    public string? IconKind { get => GetValue(IconKindProperty); set => SetValue(IconKindProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Message { get => GetValue(MessageProperty); set => SetValue(MessageProperty, value); }
}

/// <summary>Bidang formulir: label, penanda wajib, petunjuk, dan pesan galat di bawah input (Content).</summary>
public sealed class FormField : ContentControl
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<FormField, string?>(nameof(Label));
    public static readonly StyledProperty<string?> HintProperty = AvaloniaProperty.Register<FormField, string?>(nameof(Hint));
    public static readonly StyledProperty<string?> ErrorProperty = AvaloniaProperty.Register<FormField, string?>(nameof(Error));
    public static readonly StyledProperty<bool> IsRequiredProperty = AvaloniaProperty.Register<FormField, bool>(nameof(IsRequired));

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string? Hint { get => GetValue(HintProperty); set => SetValue(HintProperty, value); }
    public string? Error { get => GetValue(ErrorProperty); set => SetValue(ErrorProperty, value); }
    public bool IsRequired { get => GetValue(IsRequiredProperty); set => SetValue(IsRequiredProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ErrorProperty)
        {
            PseudoClasses.Set(":error", !string.IsNullOrEmpty(Error));
        }
    }
}

/// <summary>Banner di dalam halaman (info, success, warning, error, ai); Content berisi aksi opsional.</summary>
public sealed class NotificationBar : ContentControl
{
    public static readonly StyledProperty<string> ToneProperty = AvaloniaProperty.Register<NotificationBar, string>(nameof(Tone), "info");
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<NotificationBar, string?>(nameof(Title));
    public static readonly StyledProperty<string?> MessageProperty = AvaloniaProperty.Register<NotificationBar, string?>(nameof(Message));

    public NotificationBar() => ApplyTone();

    public string Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Message { get => GetValue(MessageProperty); set => SetValue(MessageProperty, value); }

    public string IconKind => Tone switch
    {
        "success" => "check-circle",
        "warning" or "error" => "alert-triangle",
        "ai" => "sparkle",
        _ => "info",
    };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ToneProperty)
        {
            ApplyTone();
            RaisePropertyChanged(IconKindProperty, string.Empty, IconKind);
        }
    }

    public static readonly DirectProperty<NotificationBar, string> IconKindProperty =
        AvaloniaProperty.RegisterDirect<NotificationBar, string>(nameof(IconKind), o => o.IconKind);

    private void ApplyTone()
    {
        foreach (var t in new[] { "info", "success", "warning", "error", "ai" })
        {
            PseudoClasses.Set(":" + t, t == Tone);
        }
    }
}

/// <summary>Kartu metrik dasbor: label, nilai, dan catatan.</summary>
public sealed class MetricCard : TemplatedControl
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<MetricCard, string?>(nameof(Label));
    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<MetricCard, string?>(nameof(Value));
    public static readonly StyledProperty<string?> NoteProperty = AvaloniaProperty.Register<MetricCard, string?>(nameof(Note));

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string? Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string? Note { get => GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
}
