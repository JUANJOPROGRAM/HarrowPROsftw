using System.Collections.ObjectModel;
using HarrowStudio.Domain;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HarrowStudio.Desktop.Views;

/// <summary>Diálogo para crear o editar una macro.</summary>
public sealed partial class MacroEditorDialog : ContentDialog
{
    private const int MaxMilliseconds = 10_000;

    private static readonly string[] StepButtons =
        ["A", "B", "X", "Y", "LB", "RB", "LT", "RT", "L3", "R3", "D-pad ↑", "D-pad ↓", "D-pad ←", "D-pad →"];

    private readonly ObservableCollection<StepView> _steps = [];
    private readonly HashSet<string> _otherNames;

    public MacroDefinition? Result { get; private set; }

    /// <param name="existingMacroNames">Nombres de todas las macros que ya existen.</param>
    /// <param name="editing">Macro que se edita, o null para crear una nueva.</param>
    public MacroEditorDialog(IEnumerable<string> existingMacroNames, MacroDefinition? editing = null)
    {
        InitializeComponent();
        _otherNames = new HashSet<string>(existingMacroNames, StringComparer.OrdinalIgnoreCase);

        ButtonBox.ItemsSource = StepButtons;
        ButtonBox.SelectedIndex = 0;
        StepList.ItemsSource = _steps;

        if (editing is not null)
        {
            _otherNames.Remove(editing.Name);
            Title = "Editar macro";
            NameBox.Text = editing.Name;
            foreach (var step in editing.Steps)
                _steps.Add(new StepView(new MacroStep { Button = step.Button, DurationMs = step.DurationMs, DelayMs = step.DelayMs }, 0));
        }
        else
        {
            Title = "Nueva macro";
        }

        Renumber();
        Opened += (_, _) =>
        {
            NameBox.Focus(FocusState.Programmatic);
            NameBox.SelectAll();
        };
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    private void AddStep_Click(object sender, RoutedEventArgs e)
    {
        var duration = DurationBox.Value;
        if (double.IsNaN(duration) || duration < 1 || duration > MaxMilliseconds)
        {
            ShowError($"La pulsación debe durar entre 1 y {MaxMilliseconds} ms.");
            return;
        }
        var delay = DelayBox.Value;
        if (double.IsNaN(delay) || delay < 0 || delay > MaxMilliseconds)
        {
            ShowError($"La espera debe estar entre 0 y {MaxMilliseconds} ms.");
            return;
        }

        ErrorBar.IsOpen = false;
        var button = ButtonBox.SelectedItem?.ToString() ?? "A";
        _steps.Add(new StepView(new MacroStep { Button = button, DurationMs = (int)duration, DelayMs = (int)delay }, _steps.Count + 1));
        Renumber();
        StepList.ScrollIntoView(_steps[^1]);
    }

    private static StepView? StepOf(object sender) => (sender as FrameworkElement)?.DataContext as StepView;

    private void RemoveStep_Click(object sender, RoutedEventArgs e)
    {
        if (StepOf(sender) is not { } step) return;
        _steps.Remove(step);
        Renumber();
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => Move(sender, -1);

    private void MoveDown_Click(object sender, RoutedEventArgs e) => Move(sender, 1);

    private void Move(object sender, int offset)
    {
        if (StepOf(sender) is not { } step) return;
        var from = _steps.IndexOf(step);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= _steps.Count) return;
        _steps.Move(from, to);
        Renumber();
    }

    private void Renumber()
    {
        for (var index = 0; index < _steps.Count; index++)
        {
            _steps[index].Number = index + 1;
            _steps[index].CanMoveUp = index > 0;
            _steps[index].CanMoveDown = index < _steps.Count - 1;
        }
        StepCount.Text = _steps.Count == 1 ? "1 paso" : $"{_steps.Count} pasos";
        EmptyHint.Visibility = _steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var name = NameBox.Text.Trim();
        string? error = null;
        if (name.Length == 0) error = "Escribe un nombre para la macro.";
        else if (_otherNames.Contains(name)) error = "Ya tienes una macro con ese nombre.";
        else if (ControlCatalog.Sources.Any(source => string.Equals(source, name, StringComparison.OrdinalIgnoreCase)))
            error = "Ese nombre coincide con un botón del mando. Elige otro.";
        else if (_steps.Count == 0) error = "Añade al menos un paso.";

        if (error is not null)
        {
            args.Cancel = true;
            ShowError(error);
            return;
        }

        Result = new MacroDefinition { Name = name, Steps = _steps.Select(step => step.Step).ToList() };
    }
}
