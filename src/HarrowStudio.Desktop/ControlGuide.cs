namespace HarrowStudio.Desktop;

/// <summary>Un apartado de la guía: pasos numerados y, si hace falta, una aclaración.</summary>
public sealed record GuideSection(string Title, IReadOnlyList<string> Steps, string Note = "")
{
    public IReadOnlyList<GuideStep> NumberedSteps { get; } = Steps.Select((text, index) => new GuideStep($"{index + 1}.", text)).ToList();
    public override string ToString() => Title;
}

public sealed record GuideStep(string Number, string Text)
{
    public override string ToString() => $"{Number} {Text}";
}

/// <summary>
/// Qué hace y cómo se configura un botón que gestiona el propio mando: Windows no lo ve, así que no se puede
/// asignar desde la app. Los pasos salen del manual del G808 Pro.
/// </summary>
/// <param name="TestHint">Qué pulsar para comprobarlo con el mando conectado; vacío si no hay nada que comprobar.</param>
public sealed record ControlGuide(string Summary, string Sentence, IReadOnlyList<GuideSection> Sections, string TestHint = "")
{
    public const string Group = "Traseros y funciones";

    /// <summary>La fila de la prueba de vibración: no es un botón, pero va en la lista con ellos.</summary>
    public const string Vibration = "Vibración";

    private static readonly GuideSection KeyboardMode = new(
        "Usar el mando como teclado y ratón",
        ["Conecta el mando por cable.", "Mantén TURBO y CLEAR a la vez durante 3 segundos."],
        "Con el receptor inalámbrico no funciona.");

    /// <summary>Los botones especiales, en el orden de la lista. El nombre es el mismo que usa el modelo 3D.</summary>
    public static IReadOnlyList<(ControlInfo Info, ControlGuide Guide)> All { get; } =
    [
        (new("ML", "Trasero izq.", "ML", "Botón trasero izquierdo", Group, "ML", false, "ML"), Back("ML")),
        (new("MR", "Trasero der.", "MR", "Botón trasero derecho", Group, "MR", false, "MR"), Back("MR")),
        (new("TURBO", "Turbo", "TURBO", "Botón TURBO", Group, "\uE945", true, "TURBO"), new ControlGuide(
            "Repetición y vibración",
            "Hace que un botón se repita solo. También ajusta la vibración.",
            [
                new("Poner turbo a un botón",
                    ["Pulsa TURBO junto con el botón que quieras: se repetirá mientras lo mantengas.",
                     "Pulsa otra vez TURBO y ese botón: se repetirá solo, sin mantenerlo."]),
                new("Quitar todos los turbos", ["Mantén TURBO y Start durante 3 segundos, hasta notar una vibración corta."]),
                new("Cambiar la fuerza de la vibración",
                    ["Mantén pulsado TURBO.", "Mueve el stick derecho hacia arriba para subirla o hacia abajo para bajarla."],
                    "Hay cuatro niveles: ninguna, débil, media y fuerte."),
                new("Intercambiar A con B y X con Y", ["Mantén TURBO y el stick derecho pulsado (R3) durante 1 segundo, hasta que vibre."]),
                KeyboardMode
            ],
            "Pon turbo a un botón, toca «Escuchar el mando» y mantenlo pulsado.")),
        (new("CLEAR", "Clear", "CLEAR", "Botón CLEAR", Group, "\uE722", true, "CLEAR"), new ControlGuide(
            "Captura de pantalla",
            "Hace una captura de pantalla en el PC.",
            [
                new("Hacer una captura", ["Pulsa y suelta CLEAR, sin tocar ningún otro botón."],
                    "Necesita la barra de juegos de Xbox activada en Windows."),
                new("Cambiar el recorrido de los sticks", ["Mantén el stick derecho pulsado (R3) y CLEAR durante 1 segundo, hasta que vibre."],
                    "Pasa de un recorrido circular a uno cuadrado, que llega más lejos en las diagonales."),
                KeyboardMode
            ])),
        (new("LED", "Luz", "LED", "Botón LED", Group, "\uEA80", true, "LED"), new ControlGuide(
            "Enciende o apaga la luz",
            "Enciende o apaga la luz del mando.",
            [
                new("Encender o apagar la luz", ["Pulsa el botón LED, en el centro del mando."],
                    "El brillo no se puede cambiar desde la app: no hay una forma publicada de controlar la luz desde el PC."),
                new("Ver la luz igual en el modelo 3D", ["Toca la bombilla, arriba a la derecha del modelo."],
                    "El mando no avisa al PC cuando pulsas LED, por eso se cambia a mano. La app recuerda cómo la dejaste.")
            ])),
        (new(Vibration, Vibration, Vibration, Vibration, Group, "\uE877", true, Vibration), new ControlGuide(
            "", "Prueba los dos motores. No cambia el nivel guardado en el mando ni los juegos.", []))
    ];

    private static ControlGuide Back(string name) => new(
        "Macro guardada en el mando",
        "Reproduce los botones que grabes. Se guarda en el mando y funciona dentro de los juegos.",
        [
            new("Grabar",
                [$"Mantén {name} durante 5 segundos, hasta que las luces 2 y 3 parpadeen despacio.",
                 "Pulsa los botones en orden. El tiempo entre ellos también se graba.",
                 $"Pulsa {name} para guardar. Las luces vuelven a estar como antes."],
                "Para que repita un solo botón, graba solo ese. Admite A, B, X, Y, LB, RB, LT, RT y la cruceta."),
            new("Borrar", [$"Mantén {name} durante 8 segundos, hasta que parpadeen las cuatro luces, y suéltalo."])
        ],
        $"Toca «Escuchar el mando» y pulsa {name}: verás qué botones envía y con qué pausas.");
}

/// <summary>Apunta las pulsaciones que llegan del mando para ver qué envía un botón trasero o un turbo.</summary>
public sealed class PressRecorder
{
    private const int MaxGroups = 16;
    private readonly List<(string Name, int Count, TimeSpan First, TimeSpan Last)> _groups = [];
    private HashSet<string> _previous = [];

    public bool IsEmpty => _groups.Count == 0;

    /// <summary>Último momento con algún botón pulsado.</summary>
    public TimeSpan LastActivity { get; private set; }

    public void Start(IEnumerable<string> pressed)
    {
        _groups.Clear();
        _previous = [.. pressed];
        LastActivity = TimeSpan.Zero;
    }

    /// <summary>Procesa una lectura y devuelve si hay pulsaciones nuevas.</summary>
    public bool Read(IReadOnlyCollection<string> pressed, TimeSpan now)
    {
        if (pressed.Count > 0) LastActivity = now;
        var added = pressed.Where(button => !_previous.Contains(button)).ToList();
        _previous = [.. pressed];
        foreach (var button in added)
        {
            if (_groups.Count > 0 && _groups[^1].Name == button) _groups[^1] = _groups[^1] with { Count = _groups[^1].Count + 1, Last = now };
            else if (_groups.Count < MaxGroups) _groups.Add((button, 1, now, now));
        }
        return added.Count > 0;
    }

    /// <summary>Por ejemplo: «B, 1,0 s después A, 3,0 s después X» o «A × 24 (12 por segundo)».</summary>
    public override string ToString()
    {
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < _groups.Count; i++)
        {
            var (name, count, first, last) = _groups[i];
            if (i > 0)
            {
                var gap = (first - _groups[i - 1].Last).TotalSeconds;
                text.Append(gap < .05 ? " + " : $"\n{gap:0.0} s después: ");
            }
            text.Append(Assignment.ShortName(name));
            if (count == 1) continue;
            text.Append($" × {count}");
            if (count > 3 && last > first) text.Append($" ({(count - 1) / (last - first).TotalSeconds:0} por segundo)");
        }
        return text.ToString();
    }
}
