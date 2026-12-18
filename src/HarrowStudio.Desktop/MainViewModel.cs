using System.Collections.ObjectModel;
using System.ComponentModel;
using HarrowStudio.Application;
using HarrowStudio.Domain;
using Microsoft.UI.Dispatching;

namespace HarrowStudio.Desktop;

public sealed class MainViewModel : Observable
{
    private const string DefaultProfileName = "Perfil principal";
    private const string SavedText = "Guardado automáticamente";

    private readonly ProfileService _profiles;
    private readonly IControllerInput _controllerInput;
    private readonly List<ButtonBinding> _extraBindings = [];
    private readonly DispatcherQueueTimer _saveTimer;
    private readonly SemaphoreSlim _saveGate = new(1, 1);

    private ControllerProfile _profile = ControllerProfile.CreateDefault();
    private ControllerState _controller = new();
    private ControlRow? _selectedControl;
    private MacroItem? _selectedMacro;
    private string _editorMode = Assignment.Button;
    private string _profileName = DefaultProfileName;
    private string _saveLabel = SavedText;
    private bool _saveFailed;
    private bool _loading = true;
    private bool _dirty;
    private bool _rebuildingMacros;
    private int _batchDepth;
    private bool _batchPending;

    public MainViewModel(ProfileService profiles, IControllerInput controllerInput)
    {
        _profiles = profiles;
        _controllerInput = controllerInput;

        TargetGroups = ControlCatalog.Groups
            .Select(group => new TargetGroup(
                group,
                ControlCatalog.All.Where(info => info.Group == group).Select(info => new TargetOption(info))))
            .ToList();

        // El modelo se crea en el hilo de interfaz: el temporizador de guardado vive en su cola.
        _saveTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(300);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += async (_, _) => await FlushAsync();
    }

    // ---- Datos ----

    public ObservableCollection<ControlRow> Controls { get; } = [];

    /// <summary>Traseros, TURBO, CLEAR y LED: van en la lista, pero no forman parte del perfil.</summary>
    private readonly IReadOnlyList<ControlRow> _guideRows = ControlGuide.All
        .Select(item => new ControlRow(item.Info, new ButtonBinding(item.Info.Source, item.Info.Source), item.Guide)).ToList();

    /// <summary>Los controles agrupados (Botones, Gatillos...), para la lista; se rehace al cargar.</summary>
    public IReadOnlyList<ControlGroup> ControlGroups { get; private set; } = [];
    public ObservableCollection<MacroItem> Macros { get; } = [];
    public ObservableCollection<ControlRow> ModifiedControls { get; } = [];
    public IReadOnlyList<TargetGroup> TargetGroups { get; }

    public event EventHandler? StateRead;
    public event EventHandler? AssignmentsChanged;

    // ---- Selección y editor ----

    public ControlRow? SelectedControl
    {
        get => _selectedControl;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedControl)) return;
            SelectInternal(value);
        }
    }

    public string? SelectedSource
    {
        get => _selectedControl?.Source;
        set
        {
            if (value is null) return;
            var row = Controls.Concat(_guideRows).FirstOrDefault(item => item.Source == value);
            if (row is not null) SelectedControl = row;
        }
    }

    public string EditorMode => _editorMode;

    public ControlGuide? Guide => _selectedControl?.Guide;
    public bool IsGuide => Guide is not null;
    public bool IsAssignable => !IsGuide;

    public bool ShowTargets => _editorMode is Assignment.Button or Assignment.Turbo;
    public bool ShowMacroPicker => _editorMode == Assignment.Macro;
    public bool CanReset => _selectedControl?.IsModified == true;

    public MacroItem? SelectedControlMacro
    {
        get
        {
            var binding = _selectedControl?.Binding;
            return binding is { Action: Assignment.Macro }
                ? Macros.FirstOrDefault(macro => macro.Name == binding.TargetButton)
                : null;
        }
        // La lista devuelve el mismo valor que acaba de recibir: reasignarlo la avisaría de nuevo, sin fin.
        set { if (value is not null && !ReferenceEquals(value, SelectedControlMacro)) AssignMacro(value); }
    }

    public MacroItem? SelectedMacro
    {
        get => _selectedMacro;
        set
        {
            if (_rebuildingMacros || value is null || ReferenceEquals(value, _selectedMacro)) return;
            _selectedMacro = value;
            Raise();
        }
    }

    public bool HasMacros => _profile.Macros.Count > 0;
    public bool HasNoMacros => !HasMacros;
    public int MacroCount => _profile.Macros.Count;
    public string MacroCountText => MacroCount == 1 ? "1 macro" : $"{MacroCount} macros";

    // ---- Mando en vivo ----

    public ControllerState Controller => _controller;
    public bool IsConnected => _controller.IsConnected;
    public bool IsDisconnected => !_controller.IsConnected;
    public string ConnectionLabel => _controller.IsConnected ? $"Conectado · {_controller.InputMode}" : "Sin conectar";

    private static readonly string LightFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarrowStudio", "light.txt");
    private bool _isLightOn = Demo.IsEnabled || !File.Exists(LightFile) || ReadLight();

    /// <summary>Si el modelo 3D se ve con la luz encendida. El mando no avisa al pulsar LED, así que lo indica el usuario.</summary>
    public bool IsLightOn
    {
        get => _isLightOn;
        set
        {
            if (_isLightOn == value) return;
            _isLightOn = value;
            Raise();
            if (Demo.IsEnabled) return;
            try { File.WriteAllText(LightFile, value ? "on" : "off"); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { ErrorLog.Write("Luz", exception); }
        }
    }

    private static bool ReadLight()
    {
        try { return File.ReadAllText(LightFile).Trim() != "off"; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return true; }
    }
    public string PressedSummary => _controller.PressedButtons.Count == 0
        ? "Sin pulsar"
        : string.Join(" · ", _controller.PressedButtons.OrderBy(ButtonOrder));

    // ---- Perfil ----

    public string ProfileName
    {
        get => _profileName;
        set
        {
            value ??= string.Empty;
            if (_profileName == value) return;
            _profileName = value;
            Raise();
            RequestSave();
        }
    }

    public int ModifiedCount => ModifiedControls.Count;
    public bool HasModified => ModifiedControls.Count > 0;
    public string ModifiedSummary => ModifiedControls.Count == 0
        ? "Todos los controles funcionan como vienen de origen."
        : $"{ModifiedControls.Count} de {Controls.Count} controles modificados";

    public string ProfileFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarrowStudio", "profiles");

    public string SaveLabel => _saveLabel;
    public bool SaveFailed => _saveFailed;

    public bool HasPendingSave => _dirty || _saveTimer.IsRunning;

    // ---- Carga ----

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var profile = await _profiles.LoadAsync() ?? ControllerProfile.CreateDefault();
            profile.Bindings ??= [];
            profile.Macros ??= [];
            _profile = profile;

            foreach (var old in Controls) old.Binding.PropertyChanged -= OnBindingPropertyChanged;
            Controls.Clear();
            _extraBindings.Clear();

            foreach (var info in ControlCatalog.All)
            {
                var binding = profile.Bindings.FirstOrDefault(item => item?.SourceButton == info.Source)
                              ?? new ButtonBinding(info.Source, info.Source);
                Normalize(binding, info.Source);
                binding.PropertyChanged += OnBindingPropertyChanged;
                Controls.Add(new ControlRow(info, binding));
            }

            foreach (var other in profile.Bindings.Where(item => item is not null && !ControlCatalog.IsSource(item.SourceButton)))
                _extraBindings.Add(other);

            _profileName = string.IsNullOrWhiteSpace(profile.Name) ? DefaultProfileName : profile.Name;
            RebuildMacros(null);
            UpdateMacroUsers();
            RefreshModified();
            ControlGroups =
            [
                new ControlGroup(ControlGuide.Group, _guideRows),
                .. ControlCatalog.Groups.Select(group => new ControlGroup(group, Controls.Where(row => row.Group == group)))
            ];
            Raise(nameof(ControlGroups));
            SelectInternal(Controls[0]);
        }
        finally
        {
            _loading = false;
        }

        RaiseAll();
    }

    /// <summary>Corrige datos antiguos o incompletos de una asignación.</summary>
    private void Normalize(ButtonBinding binding, string source)
    {
        binding.TargetButton ??= source;
        if (binding.TargetButton == Assignment.LegacyUnassigned)
        {
            binding.Action = Assignment.Disabled;
            binding.TargetButton = source;
            return;
        }

        switch (binding.Action)
        {
            case Assignment.Button:
            case Assignment.Turbo:
                if (!ControlCatalog.IsSource(binding.TargetButton)) binding.TargetButton = source;
                break;
            case Assignment.Macro:
                if (!IsMacroName(binding.TargetButton))
                {
                    binding.Action = Assignment.Button;
                    binding.TargetButton = source;
                }
                break;
            case Assignment.Disabled:
                break;
            default:
                binding.Action = Assignment.Button;
                if (!ControlCatalog.IsSource(binding.TargetButton)) binding.TargetButton = source;
                break;
        }
    }

    private bool IsMacroName(string? name) => _profile.Macros.Any(macro => macro.Name == name);

    // ---- Selección ----

    private void SelectInternal(ControlRow row)
    {
        _selectedControl = row;
        _editorMode = row.Binding.Action;
        Raise(nameof(SelectedControl));
        Raise(nameof(SelectedSource));
        Raise(nameof(Guide));
        Raise(nameof(IsGuide));
        Raise(nameof(IsAssignable));
        NotifyEditor();
    }

    private void NotifyEditor()
    {
        Raise(nameof(EditorMode));
        Raise(nameof(ShowTargets));
        Raise(nameof(ShowMacroPicker));
        Raise(nameof(CanReset));
        Raise(nameof(SelectedControlMacro));
        UpdateTargets();
    }

    private void UpdateTargets()
    {
        var binding = _selectedControl?.Binding;
        var selected = binding is { Action: Assignment.Button or Assignment.Turbo } ? binding.TargetButton : null;
        foreach (var option in TargetGroups.SelectMany(group => group))
            option.IsSelected = option.Source == selected;
    }

    // ---- Edición de asignaciones ----

    public void SetMode(string mode)
    {
        var row = _selectedControl;
        if (row is null || !Assignment.IsKnownAction(mode)) return;
        var binding = row.Binding;

        RunBatch(() =>
        {
            switch (mode)
            {
                case Assignment.Macro:
                    if (!IsMacroName(binding.TargetButton))
                    {
                        var first = _profile.Macros.FirstOrDefault();
                        if (first is null)
                        {
                            // Sin macros no se cambia la asignación: se enseña el estado vacío.
                            _editorMode = Assignment.Macro;
                            return;
                        }
                        binding.TargetButton = first.Name;
                    }
                    binding.Action = Assignment.Macro;
                    break;
                case Assignment.Button:
                case Assignment.Turbo:
                    if (!ControlCatalog.IsSource(binding.TargetButton)) binding.TargetButton = row.Source;
                    binding.Action = mode;
                    break;
                default:
                    binding.Action = Assignment.Disabled;
                    break;
            }
        });

        _editorMode = mode;
        NotifyEditor();
    }

    public void AssignTarget(string source)
    {
        var row = _selectedControl;
        if (row is null || !ShowTargets || !ControlCatalog.IsSource(source)) return;
        RunBatch(() =>
        {
            row.Binding.TargetButton = source;
            row.Binding.Action = _editorMode;
        });
    }

    public void AssignMacro(MacroItem macro)
    {
        var row = _selectedControl;
        if (row is null) return;
        RunBatch(() =>
        {
            row.Binding.TargetButton = macro.Name;
            row.Binding.Action = Assignment.Macro;
        });
        _editorMode = Assignment.Macro;
        NotifyEditor();
    }

    public void ResetSelected()
    {
        if (_selectedControl is null) return;
        RunBatch(() => ResetBinding(_selectedControl));
        _editorMode = Assignment.Button;
        NotifyEditor();
    }

    public void ResetAll()
    {
        RunBatch(() => { foreach (var row in Controls) ResetBinding(row); });
        if (_selectedControl is not null) _editorMode = Assignment.Button;
        NotifyEditor();
    }

    private static void ResetBinding(ControlRow row)
    {
        row.Binding.TargetButton = row.Source;
        row.Binding.Action = Assignment.Button;
    }

    public string DescribeControl(string source) =>
        _guideRows.FirstOrDefault(row => row.Source == source)?.Guide!.Summary
        ?? Controls.FirstOrDefault(row => row.Source == source)?.Summary ?? string.Empty;

    private void OnBindingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var row = Controls.FirstOrDefault(item => ReferenceEquals(item.Binding, sender));
        row?.Refresh();
        if (_loading) return;
        if (_batchDepth > 0) { _batchPending = true; return; }
        AfterAssignmentsChanged();
    }

    private void RunBatch(Action change)
    {
        _batchDepth++;
        try { change(); }
        finally
        {
            _batchDepth--;
            if (_batchDepth == 0 && _batchPending)
            {
                _batchPending = false;
                AfterAssignmentsChanged();
            }
        }
    }

    private void AfterAssignmentsChanged()
    {
        if (_selectedControl is not null) _editorMode = _selectedControl.Binding.Action;
        NotifyEditor();
        UpdateMacroUsers();
        RefreshModified();
        RequestSave();
        AssignmentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshModified()
    {
        var modified = Controls.Where(row => row.IsModified).ToList();
        if (!modified.SequenceEqual(ModifiedControls))
        {
            ModifiedControls.Clear();
            foreach (var row in modified) ModifiedControls.Add(row);
        }
        Raise(nameof(ModifiedCount));
        Raise(nameof(HasModified));
        Raise(nameof(ModifiedSummary));
    }

    // ---- Macros ----

    public MacroItem AddMacro(MacroDefinition definition, bool assignToSelected)
    {
        _profile.Macros.Add(definition);
        RebuildMacros(definition.Name);
        UpdateMacroUsers();
        RequestSave();
        var item = Macros.First(macro => macro.Name == definition.Name);
        if (assignToSelected) AssignMacro(item);
        return item;
    }

    public void ReplaceMacro(MacroItem item, MacroDefinition definition)
    {
        var index = _profile.Macros.IndexOf(item.Definition);
        if (index < 0) return;
        var oldName = item.Name;
        _profile.Macros[index] = definition;
        if (oldName != definition.Name)
        {
            RunBatch(() =>
            {
                foreach (var row in Controls.Where(row => row.Binding.Action == Assignment.Macro && row.Binding.TargetButton == oldName))
                    row.Binding.TargetButton = definition.Name;
            });
        }
        RebuildMacros(definition.Name);
        UpdateMacroUsers();
        RequestSave();
        AssignmentsChanged?.Invoke(this, EventArgs.Empty);
        NotifyEditor();
    }

    public void DeleteMacro(MacroItem item)
    {
        var name = item.Name;
        RunBatch(() =>
        {
            foreach (var row in Controls.Where(row => row.Binding.Action == Assignment.Macro && row.Binding.TargetButton == name))
                ResetBinding(row);
        });
        _profile.Macros.Remove(item.Definition);
        RebuildMacros(null);
        UpdateMacroUsers();
        RequestSave();
        AssignmentsChanged?.Invoke(this, EventArgs.Empty);
        if (_selectedControl is not null) _editorMode = _selectedControl.Binding.Action;
        NotifyEditor();
    }

    private void RebuildMacros(string? selectName)
    {
        var keep = selectName ?? _selectedMacro?.Name;
        _rebuildingMacros = true;
        try
        {
            Macros.Clear();
            foreach (var definition in _profile.Macros) Macros.Add(new MacroItem(definition));
        }
        finally { _rebuildingMacros = false; }

        _selectedMacro = Macros.FirstOrDefault(macro => macro.Name == keep) ?? Macros.FirstOrDefault();
        Raise(nameof(SelectedMacro));
        Raise(nameof(HasMacros));
        Raise(nameof(HasNoMacros));
        Raise(nameof(MacroCount));
        Raise(nameof(MacroCountText));
        Raise(nameof(SelectedControlMacro));
    }

    private void UpdateMacroUsers()
    {
        foreach (var macro in Macros)
        {
            var users = Controls
                .Where(row => row.Binding.Action == Assignment.Macro && row.Binding.TargetButton == macro.Name)
                .Select(row => row.Info.LongName)
                .ToList();
            macro.SetUsers(users);
        }
    }

    // ---- Mando en vivo ----

    public void PollController()
    {
        ControllerState state;
        try { state = _controllerInput.Read(); }
        catch (DllNotFoundException) { state = new ControllerState(); }
        catch (EntryPointNotFoundException) { state = new ControllerState(); }

        var previous = _controller;
        var discreteChange = previous.IsConnected != state.IsConnected
                             || previous.InputMode != state.InputMode
                             || !previous.PressedButtons.SetEquals(state.PressedButtons);
        _controller = state;

        if (discreteChange)
        {
            foreach (var row in Controls) row.IsPressed = state.PressedButtons.Contains(row.Source);
            Raise(nameof(Controller));
            Raise(nameof(IsConnected));
            Raise(nameof(IsDisconnected));
            Raise(nameof(ConnectionLabel));
            Raise(nameof(PressedSummary));
        }

        StateRead?.Invoke(this, EventArgs.Empty);
    }

    private static int ButtonOrder(string button)
    {
        var index = ControlCatalog.All.ToList().FindIndex(info => info.Source == button);
        return index < 0 ? int.MaxValue : index;
    }

    // ---- Guardado automático ----

    private void RequestSave()
    {
        if (_loading) return;
        _dirty = true;
        SetSaveState("Guardando…", false);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public Task SaveAsync()
    {
        _dirty = true;
        return FlushAsync();
    }

    /// <summary>Guarda ahora lo pendiente; no pierde cambios hechos mientras se escribe.</summary>
    public async Task FlushAsync()
    {
        _saveTimer.Stop();
        await _saveGate.WaitAsync();
        try
        {
            while (_dirty)
            {
                _dirty = false;
                var snapshot = BuildSnapshot();
                try
                {
                    await _profiles.SaveAsync(snapshot);
                    if (!_dirty) SetSaveState(SavedText, false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    SetSaveState("No se pudo guardar el perfil", true);
                    break;
                }
            }
        }
        finally
        {
            _saveGate.Release();
        }
    }

    private ControllerProfile BuildSnapshot() => new()
    {
        Name = string.IsNullOrWhiteSpace(_profileName) ? DefaultProfileName : _profileName.Trim(),
        Bindings = Controls.Select(row => CloneBinding(row.Binding)).Concat(_extraBindings.Select(CloneBinding)).ToList(),
        Macros = _profile.Macros.Select(CloneMacro).ToList()
    };

    private static ButtonBinding CloneBinding(ButtonBinding binding) =>
        new(binding.SourceButton, binding.TargetButton) { Action = binding.Action, MacroName = binding.MacroName };

    private static MacroDefinition CloneMacro(MacroDefinition macro) => new()
    {
        Name = macro.Name,
        Steps = macro.Steps.Select(step => new MacroStep
        {
            Button = step.Button,
            DurationMs = step.DurationMs,
            DelayMs = step.DelayMs
        }).ToList()
    };

    private void SetSaveState(string label, bool failed)
    {
        _saveLabel = label;
        _saveFailed = failed;
        Raise(nameof(SaveLabel));
        Raise(nameof(SaveFailed));
    }
}
