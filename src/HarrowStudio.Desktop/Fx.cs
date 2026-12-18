using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace HarrowStudio.Desktop;

/// <summary>Funciones sueltas para usar con x:Bind (visibilidad y pinceles según estado).</summary>
public static class Fx
{
    public static bool? Checked(bool value) => value;
    private static SolidColorBrush Make(byte r, byte g, byte b, byte a = 0xFF) =>
        new(Windows.UI.Color.FromArgb(a, r, g, b));

    private static readonly SolidColorBrush Positive = Make(0x79, 0xD2, 0x8D);
    private static readonly SolidColorBrush OnPositive = Make(0x0B, 0x1A, 0x10);
    private static readonly SolidColorBrush Raised = Make(0xFF, 0xFF, 0xFF, 0x1F);
    private static readonly SolidColorBrush Muted = Make(0xFF, 0xFF, 0xFF, 0xC5);
    private static readonly SolidColorBrush White = Make(0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush AccentText = Make(0xF2, 0x7E, 0x88);
    private static readonly SolidColorBrush AccentSoft = Make(0xE7, 0x47, 0x56, 0x33);
    private static readonly SolidColorBrush AccentLine = Make(0xE7, 0x47, 0x56);
    private static readonly SolidColorBrush ChipFill = Make(0xFF, 0xFF, 0xFF, 0x12);
    private static readonly SolidColorBrush ChipLine = Make(0xFF, 0xFF, 0xFF, 0x26);
    private static readonly SolidColorBrush Transparent = new(Colors.Transparent);

    public static Visibility Vis(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility VisNot(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility VisText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;

    /// <summary>Fondo de la insignia de un control: verde mientras está pulsado.</summary>
    public static Brush BadgeFill(bool pressed) => pressed ? Positive : Raised;

    /// <summary>Color de la letra de la insignia.</summary>
    public static Brush BadgeText(bool pressed) => pressed ? OnPositive : White;

    /// <summary>Punto de estado de conexión.</summary>
    public static Brush ConnectionDot(bool connected) => connected ? Positive : Muted;

    /// <summary>Texto del estado de guardado: rojo solo si falló.</summary>
    public static Brush SaveText(bool failed) => failed ? AccentText : Muted;

    public static Brush ChipBackground(bool selected) => selected ? AccentSoft : ChipFill;
    public static Brush ChipBorder(bool selected) => selected ? AccentLine : ChipLine;
    public static Brush NoBrush() => Transparent;
}
