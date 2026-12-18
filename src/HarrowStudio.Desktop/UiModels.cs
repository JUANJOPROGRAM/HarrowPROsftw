using System.ComponentModel;
using System.Runtime.CompilerServices;
using HarrowStudio.Domain;

namespace HarrowStudio.Desktop;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected void RaiseAll() => Raise(string.Empty);
}

/// <summary>Reglas y textos de una asignación (acción + destino).</summary>
public static class Assignment
{
    public const string Button = "Botón";
    public const string Macro = "Macro";
    public const string Turbo = "Turbo";
    public const string Disabled = "Desactivar";
    public const string LegacyUnassigned = "Sin asignar";

    public static bool IsKnownAction(string? action) => action is Button or Macro or Turbo or Disabled;

    public static bool IsOriginal(ButtonBinding binding, string source) =>
        binding.Action == Button && binding.TargetButton == source;

    public static string ShortName(string target) => ControlCatalog.Find(target)?.ShortName ?? target;

    /// <summary>Texto corto de lo asignado; vacío si el control está como viene.</summary>
    public static string Summary(ButtonBinding binding, string source) => binding.Action switch
    {
        Button => binding.TargetButton == source ? string.Empty : $"→ {ShortName(binding.TargetButton)}",
        Turbo => $"Turbo {ShortName(binding.TargetButton)}",
        Macro => $"Macro {binding.TargetButton}",
        Disabled => "Desactivado",
        _ => string.Empty
    };

    /// <summary>Frase con el resultado actual de la asignación.</summary>
    public static string Sentence(ButtonBinding binding, string source) => binding.Action switch
    {
        Button => binding.TargetButton == source
            ? $"Funciona como {ShortName(source)} (original)"
            : $"Funciona como {ShortName(binding.TargetButton)}",
        Turbo => $"Repite {ShortName(binding.TargetButton)} mientras lo mantienes",
        Macro => $"Ejecuta la macro {binding.TargetButton}",
        Disabled => "No hace nada",
        _ => string.Empty
    };
}

/// <summary>Un control del mando con su asignación, para las listas y el panel.</summary>
public sealed class ControlRow(ControlInfo info, ButtonBinding binding, ControlGuide? guide = null) : Observable
{
    private bool _isPressed;

    public ControlInfo Info { get; } = info;
    public ButtonBinding Binding { get; } = binding;

    /// <summary>Solo en los botones que gestiona el propio mando: no se asignan, se explican.</summary>
    public ControlGuide? Guide { get; } = guide;

    public string Source => Info.Source;
    public string Group => Info.Group;

    public bool IsPressed
    {
        get => _isPressed;
        set { if (_isPressed == value) return; _isPressed = value; Raise(); }
    }

    public bool IsModified => !Assignment.IsOriginal(Binding, Source);
    public string Summary => Assignment.Summary(Binding, Source);
    public string Sentence => Guide?.Sentence ?? Assignment.Sentence(Binding, Source);

    public override string ToString() => Info.LongName;

    public void Refresh()
    {
        Raise(nameof(IsModified));
        Raise(nameof(Summary));
        Raise(nameof(Sentence));
    }
}

/// <summary>Una ficha de la cuadrícula de botones destino.</summary>
public sealed class TargetOption(ControlInfo info) : Observable
{
    private bool _isSelected;

    public ControlInfo Info { get; } = info;
    public string Source => Info.Source;

    public override string ToString() => Info.LongName;

    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected == value) return; _isSelected = value; Raise(); }
    }
}

/// <summary>Un grupo de controles para la lista agrupada; es la propia lista de sus filas.</summary>
public sealed class ControlGroup(string name, IEnumerable<ControlRow> rows) : List<ControlRow>(rows)
{
    public string Name { get; } = name;

    /// <summary>Es lo que leen los lectores de pantalla.</summary>
    public override string ToString() => Name;
}

/// <summary>Un grupo de fichas de destino; es la propia lista de sus fichas.</summary>
public sealed class TargetGroup(string name, IEnumerable<TargetOption> options) : List<TargetOption>(options)
{
    public string Name { get; } = name;

    /// <summary>Es lo que leen los lectores de pantalla.</summary>
    public override string ToString() => Name;
}

/// <summary>Un paso de macro con datos listos para mostrar.</summary>
public sealed class StepView : Observable
{
    private int _number;
    private bool _canMoveUp;
    private bool _canMoveDown;

    public StepView(MacroStep step, int number)
    {
        Step = step;
        _number = number;
        Info = ControlCatalog.FindOrFallback(step.Button);
    }

    public MacroStep Step { get; }
    public ControlInfo Info { get; }
    public override string ToString() => $"{Info.LongName}, {DurationText}";
    public string Button => Step.Button;
    public string DurationText => $"Pulsar {Step.DurationMs} ms";
    public string DelayText => Step.DelayMs > 0 ? $"Espera {Step.DelayMs} ms" : "Sin espera";

    public int Number
    {
        get => _number;
        set { if (_number == value) return; _number = value; Raise(); }
    }

    public bool CanMoveUp
    {
        get => _canMoveUp;
        set { if (_canMoveUp == value) return; _canMoveUp = value; Raise(); }
    }

    public bool CanMoveDown
    {
        get => _canMoveDown;
        set { if (_canMoveDown == value) return; _canMoveDown = value; Raise(); }
    }
}

/// <summary>Una macro con datos listos para mostrar.</summary>
public sealed class MacroItem : Observable
{
    private IReadOnlyList<string> _users = [];

    public MacroItem(MacroDefinition definition)
    {
        Definition = definition;
        Steps = definition.Steps.Select((step, index) => new StepView(step, index + 1)).ToList();
    }

    public MacroDefinition Definition { get; }
    public override string ToString() => Name;
    public string Name => Definition.Name;
    public IReadOnlyList<StepView> Steps { get; }
    public int StepCount => Steps.Count;
    public int TotalMs => Definition.Steps.Sum(step => step.DurationMs + step.DelayMs);
    public string Summary => $"{StepCount} {(StepCount == 1 ? "paso" : "pasos")} · {TotalMs} ms";
    public string TotalText => $"{TotalMs} ms en total";

    public bool IsUsed => _users.Count > 0;
    public string UsedByText => _users.Count == 0
        ? "No la usa ningún control."
        : $"La usan: {string.Join(", ", _users)}.";

    public IReadOnlyList<string> Users => _users;

    public void SetUsers(IReadOnlyList<string> users)
    {
        if (_users.SequenceEqual(users)) return;
        _users = users;
        Raise(nameof(Users));
        Raise(nameof(IsUsed));
        Raise(nameof(UsedByText));
    }
}
