namespace HarrowStudio.Desktop;

/// <summary>Datos fijos de presentación de cada control del mando.</summary>
public sealed record ControlInfo(
    string Source,
    string Name,
    string ShortName,
    string LongName,
    string Group,
    string Glyph,
    bool IsIcon,
    string ChipLabel)
{
    /// <summary>En las fichas, la cruceta se entiende mejor con la flecha que con la palabra.</summary>
    public bool ChipUsesIcon => Group == ControlCatalog.DPadGroup;
}

public static class ControlCatalog
{
    public const string ButtonsGroup = "Botones";
    public const string TriggersGroup = "Gatillos";
    public const string SticksGroup = "Sticks";
    public const string DPadGroup = "Cruceta";

    public static IReadOnlyList<ControlInfo> All { get; } =
    [
        new("A", "Botón A", "A", "Botón A", ButtonsGroup, "A", false, "A"),
        new("B", "Botón B", "B", "Botón B", ButtonsGroup, "B", false, "B"),
        new("X", "Botón X", "X", "Botón X", ButtonsGroup, "X", false, "X"),
        new("Y", "Botón Y", "Y", "Botón Y", ButtonsGroup, "Y", false, "Y"),
        new("Back", "Back", "Back", "Botón Back", ButtonsGroup, "\uE7C4", true, "Back"),
        new("Start", "Start", "Start", "Botón Start", ButtonsGroup, "\uE700", true, "Start"),

        new("LB", "Bumper izq.", "LB", "Bumper izquierdo", TriggersGroup, "LB", false, "LB"),
        new("RB", "Bumper der.", "RB", "Bumper derecho", TriggersGroup, "RB", false, "RB"),
        new("LT", "Gatillo izq.", "LT", "Gatillo izquierdo", TriggersGroup, "LT", false, "LT"),
        new("RT", "Gatillo der.", "RT", "Gatillo derecho", TriggersGroup, "RT", false, "RT"),

        new("L3", "Stick izq.", "L3", "Stick izquierdo (pulsar)", SticksGroup, "L3", false, "L3"),
        new("R3", "Stick der.", "R3", "Stick derecho (pulsar)", SticksGroup, "R3", false, "R3"),

        new("D-pad ↑", "Arriba", "Cruceta ↑", "Cruceta arriba", DPadGroup, "\uE74A", true, "Arriba"),
        new("D-pad ↓", "Abajo", "Cruceta ↓", "Cruceta abajo", DPadGroup, "\uE74B", true, "Abajo"),
        new("D-pad ←", "Izquierda", "Cruceta ←", "Cruceta izquierda", DPadGroup, "\uE72B", true, "Izquierda"),
        new("D-pad →", "Derecha", "Cruceta →", "Cruceta derecha", DPadGroup, "\uE72A", true, "Derecha")
    ];

    public static IReadOnlyList<string> Groups { get; } = [ButtonsGroup, TriggersGroup, SticksGroup, DPadGroup];

    public static IEnumerable<string> Sources => All.Select(info => info.Source);

    public static ControlInfo? Find(string? source) =>
        source is null ? null : All.FirstOrDefault(info => string.Equals(info.Source, source, StringComparison.Ordinal));

    public static bool IsSource(string? name) => Find(name) is not null;

    /// <summary>Nombre de un botón o, si no existe en el catálogo, un nombre de repuesto.</summary>
    public static ControlInfo FindOrFallback(string? name) =>
        Find(name) ?? new ControlInfo(name ?? "", name ?? "", name ?? "", name ?? "", "", name ?? "", false, name ?? "");
}
